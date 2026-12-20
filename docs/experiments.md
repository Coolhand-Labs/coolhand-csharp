# Reading Experiments

Private API key; errors are `CoolhandHttpException` (`401` for a missing, invalid or public key).

`ListExperimentsAsync(new ListExperimentsParams { Status, Origin, Kind, WorkloadId, Page, Per })`
lists `/api/v2/experiments`, newest first: detected, bakeoff, API-registered, admin and Squishling
tests alike. It returns `Page<ExperimentSummary>`, with pagination read from the `X-*` headers. An
unknown `Status`, `Origin` or `Kind`, or a `WorkloadId` that isn't yours, is a `422`.

`GetExperimentAsync(id)` returns one `ExperimentDetail`: the summary plus its last evaluation
(`Result`) and, for a Squishling experiment, its challengers (`Revisions`). An unknown id, or another
client's experiment, is a `404`. A null or blank id throws `ArgumentException` before any request.

Binding is strict and all or nothing: a body of the wrong shape (a string where a number belongs, a
fractional or missing `N`, a missing `Conversions` on a rate score, `Arms` that isn't an array)
throws `CoolhandException` ("Experiment response did not match the expected shape: ..."), and on a
list one such row fails the whole page rather than being skipped; the message names the row as
`at [i]`, its index in the response array. A `null` row is dropped instead, and when the response
has no `X-Total-Count` header the estimated totals count only the rows kept.

```csharp
var page = await coolhand.ListExperimentsAsync(new ListExperimentsParams { Status = "running" });
var experiment = await coolhand.GetExperimentAsync(page.Items[0].Id!);
if (experiment.Result.Metrics is { } metrics)
{
    foreach (var (arm, score) in metrics.CorrectnessPassRate)
    {
        Console.WriteLine($"{arm}: {score.Conversions}/{score.N} = {score.Value} (p_winner {score.PWinner})");
    }
}
```

## Absent and null fields

The API definition requires none of an experiment's, arm's or revision's own fields, so their string
properties (`Id`, `Key`, `Kind`, `Status`, `StartedAt`, ...) are nullable and read `null` whether the
server leaves the key out or sends `null`. Collections and the evaluation never read `null`: `Arms`
and `Revisions` are empty, `Result` is empty (as for `{}`), and a metric map in `Metrics` is empty.
`Window.From`/`To` are nullable too, though the definition requires them once a window is sent. A
`null` element in a list or metric map is dropped.

## The evaluation

`Result` is empty until the first evaluation has run: `Result.Metrics` and `Result.Window` are both
`null` then. After it, `Window` is the traffic scored and `Metrics` has six metrics, each a map of arm
key to that arm's score:

| metric | score type | extra fields |
|---|---|---|
| `CorrectnessPassRate`, `Feedback`, `Failures` | `ExperimentRateScore` | `Conversions` (how many of `N` counted) |
| `CorrectnessScore`, `Cost`, `Latency` | `ExperimentAverageScore` | `Mean`, `Stddev` |

Every score has `N`, `Value`, `Delta` (against the champion; `null` for the champion), `Z`,
`Confidence` (`0.9`, `0.95`, `0.99` or `null`), `PWinner` (probability this arm is best; `null`
until every arm has data) and `Note` (why the difference wasn't tested, or `null`).

## Fields the SDK doesn't know yet

`Kind`, `Origin`, `Status`, `PrimaryMetric`, `Verdict`, `Role` and `ArmType` are strings, not enums,
so a value the server adds later reads as itself instead of failing. Keys the SDK doesn't declare are
kept in `AdditionalProperties` (a read-only `IReadOnlyDictionary<string, JsonElement>`, `null` when
there are none) at every level: the experiment, each arm and its `Declared` value, each revision,
`Result`, its `Window`, each score, and `Metrics` for a metric name the SDK doesn't list. New server
fields reach you without an SDK release:

```csharp
if (experiment.AdditionalProperties?.TryGetValue("assessment", out var assessment) == true)
{
    Console.WriteLine(assessment.GetRawText());
}
```

The records compare their lists, maps and `AdditionalProperties` by reference, so two reads of the
same JSON are `==` only when all of those are empty or absent.
