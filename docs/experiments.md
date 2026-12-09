# Reading Experiments

Private API key; errors are `CoolhandHttpException` (`401` for a missing, invalid or public key).

`ListExperimentsAsync(new ListExperimentsParams { Status, Origin, Kind, WorkloadId, Page, Per })`
lists `/api/v2/experiments`, newest first: detected, bakeoff, API-registered, admin and Squishling
tests alike. It returns `Page<ExperimentSummary>`, with pagination read from the `X-*` headers. An
unknown `Status`, `Origin` or `Kind`, or a `WorkloadId` that isn't yours, is a `422`.

`GetExperimentAsync(id)` returns one `ExperimentDetail`: the summary plus its last evaluation
(`Result`) and, for a Squishling experiment, its challengers (`Revisions`). An unknown id, or another
client's experiment, is a `404`. A blank id throws `ArgumentException` before any request.

```csharp
var page = await coolhand.ListExperimentsAsync(new ListExperimentsParams { Status = "running" });
var experiment = await coolhand.GetExperimentAsync(page.Items[0].Id);
if (experiment.Result.Metrics is { } metrics)
{
    foreach (var (arm, score) in metrics.CorrectnessPassRate)
    {
        Console.WriteLine($"{arm}: {score.Conversions}/{score.N} = {score.Value} (p_winner {score.PWinner})");
    }
}
```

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
kept in `AdditionalProperties` (a `Dictionary<string, JsonElement>`) on the experiment, on `Result`,
on each score, and on `Metrics` for a metric name the SDK doesn't list, so new server fields reach you
without an SDK release:

```csharp
if (experiment.AdditionalProperties?.TryGetValue("assessment", out var assessment) == true)
{
    Console.WriteLine(assessment.GetRawText());
}
```
