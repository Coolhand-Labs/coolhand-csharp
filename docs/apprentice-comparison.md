# Comparing a Squishling Apprentice With Its Ruby Implementation

`GetApprenticeComparisonAsync` compares a Squishling method run in apprentice mode (an LLM shadowing
the Ruby implementation, the champion, which still answers every call) with the champion, using what
people did with the champion's answers. It is read-only.

**Auth:** requires your **private** API key. The public key is refused with a 401.

```csharp
ApprenticeComparisonResponse result = await coolhand.GetApprenticeComparisonAsync(new ApprenticeComparisonParams
{
    WorkloadId = "xwjm0lgsdmy4",
    Category = ApprenticeComparisonCategory.UnresolvedDisagreement,
    Per = 50,
});
ApprenticeComparisonVerdict verdict = result.Summary.Comparison.Verdict;
```

| Option | Type | Notes |
|---|---|---|
| `WorkloadId` | `string?` | Workload hashid. An unknown workload is a 422. |
| `Since` | `TimeBound?` | Start of the window: a `DateTimeOffset` (sent as ISO-8601 UTC) or an ISO-8601 string passed through for the server to validate. Default: 30 days before `Until`. |
| `Until` | `TimeBound?` | End of the window. Default: now. `Since` must be before `Until`, at most 180 days apart. |
| `Category` | `ApprenticeComparisonCategory?` | Filters `Examples` only; the summary is unaffected. `UnresolvedDisagreement` examples come highest apprentice confidence first, the rest newest first. |
| `AnswerKey` | `string?` | The answer field compared. Default: the first field ending in `_id`. |
| `Page` | `int?` | Page of `Examples`. |
| `Per` | `int?` | Examples per page (default 25, max 100). Sent as `per`. |

`Since = DateTimeOffset.UtcNow.AddDays(-7)` and `Since = "2026-12-01T00:00:00+02:00"` both work; a blank
string throws `ArgumentException`, and so does an undefined `Category` value, before any request.

## Return value

`ApprenticeComparisonResponse`:

- `Summary`: `AnswerKey`, `Window`, `Calls`, `CallsWithoutAnswerKey`, `AgreementRate`, `Disagreements`,
  `LabelCoverage`, `Truncated` (the server's call cap was hit, so the summary covers only the newest
  calls in the window), `Counts` (calls per category, keyed by wire name such as `both_right`),
  `Comparison` (the server's paired exact sign test: `ApprenticeRight`, `ChampionRight`,
  `LegacyApprenticeRight`, `Decisive`, `MinDecisive`, `PValue`, `Verdict`), and the open-ended
  `ByChampionAnswer` and `ByApprenticeConfidence` breakdowns (`JsonObject`, because the API definition
  does not fix their shape). The verdict is computed by the server, never by the SDK.
- `Examples`: one page of calls (`LogId`, `CallId`, `CreatedAt`, `Category`, `Agree`,
  `ApprenticeAnswer`, `ChampionAnswer`, `ApprenticeConfidence`, `HumanAnswer`, `Evidence`,
  `HumanFeedbackId`).
- `Pagination`: read from the `X-Page`/`X-Per-Page`/`X-Total-Count`/`X-Total-Pages` headers, which
  count `Examples`, not the summary.

A window with no apprentice calls is a normal result with `Summary.Calls` of 0 and no examples.

## Errors

Like the other read methods, it throws rather than returning null. A non-2xx response throws
`CoolhandHttpException`, with the HTTP status on `StatusCode`:

| Status | When |
|---|---|
| 401 | No API key, an invalid key, or the public key |
| 422 | Unknown `Category` or `WorkloadId`, or a bad window. Body: `{"errors":{"field":["message"]}}` |
| 504 | The comparison timed out. Shorten the window or pass `WorkloadId` |

A network failure, or a body that is not the documented shape, throws `CoolhandException`.
