# Reading Workloads

`SearchWorkloadsAsync(new SearchWorkloadsParams { Search, IncludeArchived, IncludeSystem, IncludeTemplates, Metrics, Page, Per })`
lists `/api/v2/workloads` (private API key). `IncludeTemplates` embeds each workload's templates;
`Metrics` takes the same `MetricsWindow` as templates (see [template-search.md](template-search.md#metrics)),
adding `total_cost` and the dashboard's performance numbers. Pagination is read from the `X-*` headers.

Per-log cost is on every `SearchLogsAsync` row as `cost` (USD, `null` when it can't be priced); filter
and sort on it with `MinCost` and `Order = "cost_desc"`.

## Slug and URL

Every workload row (list, get and the upsert result) is a `JsonNode` that carries two name-derived
fields. Both are optional, so read them defensively:

- `slug`: the workload's per-client-unique, case-insensitive dashboard slug, or `null` for a row the
  server's slug backfill has not reached yet (and absent from a server that predates slugs).
- `url`: the absolute dashboard link, e.g. `https://coolhandlabs.com/c/<client>/workloads/Super-Agent`
  (absent from an older server). When `slug` is `null` the link ends in the hashid instead.

`GetWorkloadAsync(idOrSlug)` fetches one workload by its hashid **or** its slug, with the same fields as
a list row. The id is sent as given (percent-encoded, no client-side resolution), a blank id throws
`ArgumentException` before any request, and an unknown or other client's workload is a
`CoolhandHttpException` with status 404 (private API key).

```csharp
JsonNode byId = await coolhand.GetWorkloadAsync("wkl_abc");
JsonNode bySlug = await coolhand.GetWorkloadAsync("Super-Agent");   // matched case-insensitively

string? slug = bySlug["slug"]?.GetValue<string>();   // null before the backfill
string? url = bySlug["url"]?.GetValue<string>();
string id = bySlug["id"]!.GetValue<string>();        // store this
```

A slug is derived from the name and changes if the workload is renamed, so store the hashid (`id`).
Writes stay keyed on the `external_key` (`UpsertWorkloadAsync`); a slug is never sent.
