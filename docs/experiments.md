# Experiments (A/B Tests)

Coolhand tracks A/B tests ("experiments"): ones it detects in your traffic, ones you register over
the API, and ones Squishling runs on live calls. Coolhand scores each one nightly against its
`primary_metric` and records a verdict. The SDK covers four parts:

- **Register, read and end** experiments with your **private** API key.
- **The experiment event reporter** (`coolhand.Experiments`): sends Squishling's registrations,
  exposures and endings in batches with the ingest (public) key.
- **`coolhand.ExperimentStatusAsync(key)`**: checks whether an experiment should still run; it works
  with the ingest key too.
- **Experiment tags** on captured logs, so an arm can be scored on the calls you tag with it.

## Register, read and end (private API key)

```csharp
var coolhand = new Coolhand(new CoolhandOptions { ApiKey = Environment.GetEnvironmentVariable("COOLHAND_PRIVATE_API_KEY") });

Experiment? experiment = await coolhand.RegisterExperimentAsync(new RegisterExperimentParams(
    "checkout-copy", "Shorter checkout copy", new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero),
    new[]
    {
        new RegisterExperimentArm("control", "champion") { TemplateId = "tpl_hashid" },
        new RegisterExperimentArm("short", "challenger"),   // scored on the logs you tag with it
    })
{
    Hypothesis = "Shorter copy gets better feedback",
    PrimaryMetric = "feedback",
});

Page<Experiment> running = await coolhand.ListExperimentsAsync(new ListExperimentsParams { Status = "running", Per = 50 });
Experiment byKey = await coolhand.GetExperimentByKeyAsync("checkout-copy");
if (experiment is not null)   // null on a dry run
{
    Experiment same = await coolhand.GetExperimentAsync(experiment.Id!);
    await coolhand.UpdateExperimentAsync(experiment.Id!, new UpdateExperimentParams { Status = "concluded" });
}
```

| Method | Endpoint | Notes |
|---|---|---|
| `ListExperimentsAsync(params?)` | `GET /api/v2/experiments` | Filters: `Status`, `Origin`, `Kind`, `WorkloadId`, `Q` (case-insensitive substring of the key or name; blank is ignored), `Page`, `Per` (max 100). Pagination is read from the `X-*` headers. |
| `GetExperimentAsync(id)` | `GET /api/v2/experiments/{id}` | Adds `Result` (the last evaluation), `Revisions` and each arm's `Live` traffic. |
| `GetExperimentByKeyAsync(key)` | `GET /api/v2/experiments/by_key/{key}` | Each `/`-separated part of the key is percent-encoded on its own (`a#b/c` → `a%23b/c`). A key with an empty, `.` or `..` part (`a/`, `a//b`, `a/../b`) can't be put in that path, so it is refused with `ArgumentException` before sending. With the ingest key the server answers only for a Squishling experiment, with just its status fields (the rest null, `Arms` empty): use `ExperimentStatusAsync` instead. |
| `RegisterExperimentAsync(params)` | `POST /api/v2/experiments` | 2-10 arms, exactly one `champion`. Timestamps are sent as ISO-8601 UTC. |
| `UpdateExperimentAsync(id, params)` | `PATCH /api/v2/experiments/{id}` | `Name`, `Hypothesis`, `PrimaryMetric`, `EvaluateAt`, or `Status` `concluded`/`cancelled`. Only the fields given are sent; setting none throws `ArgumentException`. An ended test can't be reopened. |

Each returns an `Experiment` (`Id`, `Key`, `Name`, `Status`, `Arms`, ...; `Raw` holds the full JSON).
Enum fields are the wire strings. Every method throws `CoolhandHttpException` with `StatusCode` on a
non-2xx response: 401 for a missing or invalid key, or a public key (except `GetExperimentByKeyAsync`), 404 for an unknown id or key (or another
client's), and 422 (`{"errors": {field: [messages]}}`) for an invalid filter or body.
`RegisterExperimentAsync` and `UpdateExperimentAsync` return `null` on a dry run.

An arm registered without a template is scored on tagged logs: declare its `Declared` value (on the
arm in the response) as the experiment tag on its calls; see below.

### Live traffic per arm

On the detail view (`GetExperimentAsync`, `GetExperimentByKeyAsync` with the private key, and what
`RegisterExperimentAsync` and `UpdateExperimentAsync` return) every arm has a `Live` value: its traffic so far,
counted from its logs the way the next score will count them. The list does not carry it (`Live` is null there), and `Live` is also null on a detail arm whose `live` is missing a
required field.

```csharp
Experiment detail = await coolhand.GetExperimentAsync(id);
foreach (ExperimentArm arm in detail.Arms)
{
    Console.WriteLine($"{arm.Key} {arm.Live?.Calls} {arm.Live?.Failures} {arm.Live?.Cost.Mean} {arm.Live?.LatencyMs.Coverage}");
}
```

`ExperimentArmLive` has `AsOf` (when it was computed), `Exposures` (what Squishling reported for the arm: null
unless the experiment comes from Squishling, 0 for registered but none received yet), `FirstExposureAt` and
`LatestExposureAt` (both nullable), `Calls`, `Failures`, and `Cost` and `LatencyMs`, each an `ExperimentLiveStat`
`(N, Total, Mean, Coverage)`. `N` counts successful calls with a price or a latency; `Total` and `Mean` are null
when there are none; `Coverage` is the share (0 to 1) of the arm's successful calls that carry the value, null when
there are no successful calls. A low `Coverage` means the value is not being captured on every call. A field the
definition doesn't declare is not on these records; it is in `Raw`. To list the logs behind an arm scored on tagged logs
(`Declared` is null for the others), pass `arm.Declared.Key` and `arm.Declared.Arm` to `SearchLogsAsync` as `ExperimentKey` and `ExperimentArm`.

## The experiment event reporter (ingest key)

`coolhand.Experiments` takes Squishling's experiment events and sends them, unchanged, to
`POST /api/v2/experiment_events` with the key the client holds. The ingest key is enough.

```csharp
coolhand.Experiments.Register(registeredEvent);   // JsonObject with "type": "experiment.registered", ...
coolhand.Experiments.Expose(exposureEvent);        // "type": "experiment.exposure"
coolhand.Experiments.Ended(endedEvent);            // "type": "experiment.ended"

await coolhand.FlushAsync(TimeSpan.FromSeconds(10));   // before the process exits
```

- Each method serializes the event and queues it on the caller's thread, then returns. **Nothing ever
  throws.** The event's `type` must match the method, or the event is dropped with a warning; so is
  one that can't be serialized (e.g. a `NaN`), or that is certain to be over the server's 128KB
  per-event limit, without affecting the rest.
- A background task sends the queue one request at a time: up to 500 events per request, at most 50
  of them registrations and endings (the rest wait for the next request, in order), and under the
  10MB body limit.
- A network error, 429 or 5xx is retried once after a second. The server dedupes exposures and
  endings and upserts registrations, so a resent batch is safe. Any other failure drops the batch
  and is logged as an error, whatever `Silent` says, like a failed log submission.
- The server answers with one result per event; each `rejected` one is logged as a warning naming
  its type, experiment key and `call_id` or fingerprint. The rest of the batch is unaffected.
- At most 10,000 events are held; past that, new ones are dropped with one warning until the queue
  drains.
- `FlushAsync` (or disposing the client) waits for queued events, including ones queued while it
  waits, as it does for captured logs. Background tasks don't keep a .NET process alive, so call it
  before a short-lived process exits. While Coolhand is unreachable each batch can take two request
  timeouts (`RequestTimeout`, 30 seconds by default) before it is dropped.

Warnings go to `CoolhandLog.Sink` unless `Silent` (the default). The event fields are in the API
reference (`Report Experiment Events`).

## Should it still run? (either key)

```csharp
ExperimentStatusInfo? status = await coolhand.ExperimentStatusAsync("TicketTriage#call/haiku_is_enough");
if (status?.Status != "running") { /* use the champion */ }
```

`ExperimentStatusAsync(key)` reads `GET /api/v2/experiments/by_key/{key}` and returns `Key`,
`Status`, `StartedAt`, `EvaluateAt`, `EndedAt` and `Revisions`, each revision (one per fingerprint)
with its own `Status`. It works with either key; with the ingest key the server answers only for
experiments Squishling reported. It returns `null` for an unknown key, an unusable key, any error or
a timeout, and never throws (cancelling your `CancellationToken` still throws
`OperationCanceledException`). It gives up after 5 seconds (or `RequestTimeout`, if lower). Each
answer is cached per key for 60 seconds (the server's `Cache-Control: max-age`); a 404, timeout or
other failure for 5 seconds. Concurrent calls for one key share a request. A successful
`RegisterExperimentAsync` or `UpdateExperimentAsync` on the same service drops the cached answer for
that experiment's key.

## Experiment tags on captured logs

Declare the arm a call ran under with `WithContext`; every log captured inside is sent with
`declared.experiment = { key, arm, fingerprint }`, even with no workload or template declared.

```csharp
var ctx = new DeclaredContext().WithExperiment("TicketTriage#call/haiku_is_enough", "challenger", "3f9a1c2b4d5e");
var message = await Coolhand.WithContextAsync(ctx, () => client.Messages.Create(parameters));
```

See [declared-workloads.md](declared-workloads.md#experiment-tags) for the rules.
