# Reading Optimizations

An optimization is one of Coolhand's recommendations for cheaper, faster or better prompts and
workflows. `ListOptimizationsAsync` and `GetOptimizationAsync` are read-only. Linking feedback to an
optimization is separate: see [feedback-links.md](feedback-links.md).

Both need your **private** API key (the public key gets `401`). The client comes from the key; there is no
client id parameter.

```csharp
Page<Optimization> page = await coolhand.ListOptimizationsAsync(new ListOptimizationsParams
{
    Status = "proposed", Category = "cost_reduction", SortBy = "impact_desc", Page = 1, Per = 25,
});
foreach (Optimization o in page.Items) Console.WriteLine($"{o.Title} ({o.Impact})");

OptimizationDetail detail = await coolhand.GetOptimizationAsync(page.Items[0].Id);
if (detail.Status == "proposed") Console.WriteLine(detail.AgentInstructions);
```

## Filters

All optional; unset ones are not sent.

| Property | Values |
|---|---|
| `Status` | `draft`, `proposed`, `dismissed`, `completed`, `queued` |
| `OptimizationType` | `improvement`, `suggestion`, `setup`, `error_fix`, `operational`, `wildcard_report` |
| `Category` | `cost_reduction`, `quality_improvement`, `maintenance`, `feature_suggestion`, `best_practices`, `model_deprecation`, `system_one_migration`, `task_decomposition`, `runtime_tool_install` |
| `TemplateId`, `WorkloadId`, `OptimizationId` | hashids |
| `Search` | case-insensitive substring of the title, analysis or plan |
| `DaysBack` | created (or reopened) within this many days |
| `SortBy` | `impact_desc` (default), `complexity_asc`, `created_at_desc` |
| `Page`, `Per` | page number; page size (default 25, max 100) |

The list is a bare JSON array on the wire; `Pagination` is read from the `X-Page`, `X-Per-Page`,
`X-Total-Count` and `X-Total-Pages` headers, as for the other list calls.

## Fields

Always present: `Id`, `Title`, `Status`, `OptimizationType`, `CreatedAt` (ISO 8601 UTC) and the nullable
`Category`, `Complexity` (`low_complexity`, `medium_complexity`, `high_complexity`), `Impact` (`low_impact`,
`medium_impact`, `high_impact`), `ClientName`, `TemplateId`, `TemplateName` and `WorkloadName`.

The rest are **omitted by the server, never `null`**, when they do not apply, so they are `null` here;
`Raw` is the JSON object if you need to tell an omitted field from a null one.

| Property | Present when |
|---|---|
| `OptimizationThesis` | it has one |
| `DismissalExplanation`, `ReasonCode`, `DismissedBy` | dismissed with an explanation, a reason (`not_relevant`, `already_done`, `wrong_analysis`, `insufficient_context`, `too_risky`, `not_now`, `other`), or by a known person |
| `DismissedAt` | `Status` is `dismissed` |
| `ReopenExplanation`, `ReopenedAt` | it was reopened once |
| `Warnings` | something needs a reviewer's attention. Each has `Kind`, `Message` and `CreatedAt`; `Reason`, `FeedbackIds`, `FeedbackWorkloadIds` (`cross_workload_link`) and `PrUrl` (`pr_closed_unmerged`) depend on the kind, and new kinds can appear |
| `PrNumber`, `PrUrl` | a pull or merge request is linked |
| `Assignment` | a proposed optimization someone says they are working on: `AssignedTo`, `AssignedAt`, `DaysAgo`, `Stale`, `WorkItemUrl`. Only a hint; when `Stale` is true it has gone unresolved for 7 days or more |
| `CompletionNote`, `CompletedBy` | a completion note exists, or a known person completed it |
| `WorkItemUrl` | `Status` is `completed` and one was recorded |
| `CompletionSource` | `Status` is `completed`: `detected` (seen in LLM traffic), `fixed_by_client` (an agent or person reported it, or the fix was found already merged in your repository), `merged_change_suggestion` (a Coolhand change suggestion was merged) or `manual` |
| `CompletedAt` | `Status` is `completed` |
| `AgentInstructions` | `GetOptimizationAsync` only, and only while `Status` is `proposed` (a markdown brief) |

`DismissedBy`, `CompletedBy` and `Assignment.AssignedTo` are `OptimizationPerson` (`Name`, and `Type` of
`user` or `coolhand`). Status, type, category and the other enumerated values are strings, so a value the
server adds later still reads.

## Errors

Like the other read calls, failures throw: `CoolhandHttpException` with `StatusCode` for a non-2xx
response, `CoolhandException` for a network failure or a body that is not the expected JSON.

- `401`: missing, invalid or public key.
- `404`: `GetOptimizationAsync` with an unknown id or another client's; `ListOptimizationsAsync` with an
  `OptimizationId`, `TemplateId` or `WorkloadId` that is not yours (the same as not existing).
- `422`: an invalid `SortBy`, `Status`, `OptimizationType`, `Category` or `DaysBack`.
- `504`: the query timed out; retryable, narrow the filters.

`GetOptimizationAsync` throws `ArgumentException` before any request if the id is blank, `.` or `..`.
