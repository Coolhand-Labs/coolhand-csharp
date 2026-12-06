# Reading Workloads

`SearchWorkloadsAsync(new SearchWorkloadsParams { Search, IncludeArchived, IncludeSystem, IncludeTemplates, Metrics, Page, Per })`
lists `/api/v2/workloads` (private API key). `IncludeTemplates` embeds each workload's templates;
`Metrics` takes the same `MetricsWindow` as templates (see [template-search.md](template-search.md#metrics)),
adding `total_cost` and the dashboard's performance numbers. Pagination is read from the `X-*` headers.

Per-log cost is on every `SearchLogsAsync` row as `cost` (USD, `null` when it can't be priced); filter
and sort on it with `MinCost` and `Order = "cost_desc"`.

## `GetWorkloadAsync(id)`

```csharp
var workload = await coolhand.GetWorkloadAsync("j35494sql6yd");
workload["name"]!.GetValue<string>();
```

`id` is the workload hashid, the `id` from `SearchWorkloadsAsync` (private API key). Returns one row with
the same fields as a list row (`external_key`, `reporter`, `maturity`, `maturity_override`,
`archive_suggested` and the counts included), except there is no `metrics` or `templates`; those are
list-only. It is not filtered beyond ownership: archived and system workloads are returned too.

A blank `id` or a bare `.`/`..` throws `ArgumentException` before any request. A non-2xx response throws
`CoolhandHttpException` with the status on `StatusCode`:

| Status | Meaning |
|---|---|
| `401` | Missing, invalid or public API key |
| `404` | The id does not exist or belongs to another client (existence is not disclosed) |
| `504` | A statement timeout. Retryable; there is nothing to narrow |
