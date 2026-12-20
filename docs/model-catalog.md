# Reading the Model Catalog

The public model and pricing catalog (the models Coolhand tracks, with their per-token prices) needs
no API key, but anonymous callers are limited to 1 request per minute per IP.

```csharp
var catalog = new ModelCatalogService();
IReadOnlyList<JsonNode> models = await catalog.SearchModelsAsync(new SearchModelsParams
{
    SourceApi = "openai",
    Capability = new[] { "vision" },
    Sort = "per_input_cost asc",
});
double? perInputToken = models[0]["per_input_cost_per_token"]?.GetValue<double>();
JsonNode model = await catalog.GetModelAsync(models[0]["slug"]!.GetValue<string>());     // pricing tiers, batch and reasoning costs, history
```

`SearchModelsAsync` returns one unpaginated array; every row carries its `slug`, so a row can be passed
straight to `GetModelAsync`. Named filters are sent as:

| Property | Query parameter |
| --- | --- |
| `SourceApi` | `q[source_api_eq]` |
| `Provider` | `q[provider_eq]` |
| `Model` | `q[model_cont]` |
| `ModelType` | `q[model_type_eq]` |
| `Sort` | `q[s]` |
| `Capability`, `InputModality`, `OutputModality` | `capability`, `input_modality`, `output_modality` (comma-joined) |
| `AvailableForBakeoff`, `IncludeDeprecated` | `available_for_bakeoff`, `include_deprecated` (`false` is sent as `false`; the server includes deprecated models by default, so `IncludeDeprecated = false` hides them) |

Blank strings and empty lists are not sent. `Predicates` sends any other Ransack predicate as
`q[<name>]` (null and blank values are skipped; a blank name or a list value throws `ArgumentException`
before any request); a named property wins over a predicate with the same key:

```csharp
new SearchModelsParams
{
    Predicates = new Dictionary<string, object?> { ["per_input_cost_lteq"] = 0.000001m, ["context_window_gteq"] = 100000 },
}
```

The ransackable fields are `source_api`, `model`, `display_name`, `provider`, `deprecated_at`,
`updated_at`, `per_input_cost`, `per_output_cost`, `per_input_cost_batch`, `per_output_cost_batch`,
`per_cached_input_cost`, `per_reasoning_output_cost`, `slug`, `model_type`, `size_tier`,
`context_window`, `max_output_tokens`, `weights_access`, `weights_license` and `knowledge_cutoff`;
append a Ransack predicate suffix such as `_eq`, `_cont`, `_gteq` or `_lteq`. An unknown filter is a
400 (`CoolhandHttpException`).

`GetModelAsync` takes a model's `slug` and returns the full record. An unknown slug is a 404
(`CoolhandHttpException`); a blank slug (or `.` or `..`) throws `ArgumentException` before any request.

Anonymous callers are limited to 1 request per minute per IP; beyond that the server answers 429
("Rate limit exceeded. Maximum 1 request per minute."). Only your **private** API key lifts the limit; a
public API key does not (it is meant to be published, so it cannot prove identity). A key
(`ServiceConfig.ApiKey`, else `COOLHAND_API_KEY`) is sent as `X-API-Key`; pass `ApiKey = ""` to stay
anonymous. A rejected key is a 401, never an anonymous retry. A `Coolhand` client exposes the same two
methods and sends its own key, which lifts the limit only if it is the private key.

The whole catalog comes back in one call, so cache the result instead of calling repeatedly.
