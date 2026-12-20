using System.Text.Json.Nodes;
using CoolhandLabs.Internal;
using CoolhandLabs.Models;

namespace CoolhandLabs.Services;

/// <summary>LLM request templates: list/search, get one, and upsert by key (<c>/api/v2/llm_request_templates</c>).</summary>
public sealed class TemplateService : BaseService
{
    /// <summary>Creates the service.</summary>
    public TemplateService(ServiceConfig config) : base(config, "/api/v2/llm_request_templates") { }

    internal static async Task<UpsertResult?> ToResult(Task<Upserted?> upsert)
    {
        var upserted = await upsert.ConfigureAwait(false);
        return upserted is null ? null : new UpsertResult(upserted.Record, upserted.Created);
    }

    internal static Query Metrics(Query q, MetricsWindow? m)
    {
        var w = m ?? new MetricsWindow();
        return q.Set("include_metrics", w.IncludeMetrics)
            .Set("days_back", w.DaysBack)
            .Set("since", ToTimestampParam(w.Since))
            .Set("until", ToTimestampParam(w.Until));
    }

    /// <summary>Lists templates, filtered and paginated (private API key).</summary>
    public Task<Page<JsonNode>> SearchTemplatesAsync(SearchTemplatesParams? parameters = null, CancellationToken ct = default)
    {
        var p = parameters ?? new SearchTemplatesParams();
        var q = new Query()
            .Set("search", p.Search)
            .Set("workload_id", p.WorkloadId)
            .Set("status", p.Status)
            .Set("include_deprecated", p.IncludeDeprecated)
            .Set("include_system", p.IncludeSystem);
        Metrics(q, p.Metrics).Set("page", p.Page).Set("per", p.Per);
        return ListPageAsync(q.AppendTo(ApiEndpoint), "Template", p.Page, p.Per, ct);
    }

    /// <summary>One template by hashid, with its prompt patterns; metrics included unless <c>IncludeMetrics</c> is false.</summary>
    public Task<JsonNode> GetTemplateAsync(string id, MetricsWindow? metrics = null, CancellationToken ct = default)
    {
        var url = BuildResourceUrl(id, "getTemplate: id must be a non-empty string");
        return GetJsonAsync(Metrics(new Query(), metrics).AppendTo(url), "Template", ct);
    }

    /// <summary>Creates or updates a template by key (private API key); null on a dry run.</summary>
    public Task<UpsertResult?> UpsertAsync(UpsertTemplateParams parameters, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var body = new JsonObject();
        if (parameters.Name is not null) body["name"] = parameters.Name;
        if (parameters.Reporter is not null) body["reporter"] = parameters.Reporter;
        if (parameters.WorkloadId is not null || parameters.WorkloadKey is not null)
        {
            if (!JsText.IsBlank(parameters.WorkloadId))
            {
                body["workload_id"] = parameters.WorkloadId;
            }
            else if (!JsText.IsBlank(parameters.WorkloadKey))
            {
                var problem = EntityKeys.KeyProblem(parameters.WorkloadKey!);
                if (problem is not null)
                {
                    throw new ArgumentException("Template upsert: workload key " + problem + " (got: \"" + parameters.WorkloadKey + "\")");
                }
                body["workload_key"] = parameters.WorkloadKey;
            }
            else
            {
                throw new ArgumentException("Template upsert: workload must be { id } or { key } with a non-blank string");
            }
        }
        return ToResult(PutByKeyAsync(parameters.Key, body, "Template", ct));
    }
}

/// <summary>Step templates: recurring steps detected in captured agent sessions (<c>/api/v2/step_templates</c>).</summary>
public sealed class StepTemplateService : BaseService
{
    /// <summary>Creates the service.</summary>
    public StepTemplateService(ServiceConfig config) : base(config, "/api/v2/step_templates") { }

    /// <summary>Lists step templates (private API key).</summary>
    public Task<Page<JsonNode>> ListStepTemplatesAsync(ListStepTemplatesParams? parameters = null, CancellationToken ct = default)
    {
        var p = parameters ?? new ListStepTemplatesParams();
        var q = new Query()
            .Set("search", p.Search)
            .Set("step_type", p.StepType)
            .Set("include_metrics", p.IncludeMetrics)
            .Set("page", p.Page)
            .Set("per", p.Per);
        return ListPageAsync(q.AppendTo(ApiEndpoint), "Step template", p.Page, p.Per, ct);
    }

    /// <summary>One step template by its integer id; metrics included unless <paramref name="includeMetrics"/> is false.</summary>
    /// <exception cref="ArgumentException">If <paramref name="id"/> is not a positive safe integer.</exception>
    public Task<JsonNode> GetStepTemplateAsync(long id, bool? includeMetrics = null, CancellationToken ct = default)
    {
        if (id <= 0 || id > 9_007_199_254_740_991L) throw new ArgumentException("getStepTemplate: id must be a positive integer");
        return GetJsonAsync(new Query().Set("include_metrics", includeMetrics).AppendTo(ApiEndpoint + "/" + id), "Step template", ct);
    }
}

/// <summary>Workloads: list with cost/performance metrics, and upsert by key (<c>/api/v2/workloads</c>).</summary>
public sealed class WorkloadService : BaseService
{
    /// <summary>Creates the service.</summary>
    public WorkloadService(ServiceConfig config) : base(config, "/api/v2/workloads") { }

    /// <summary>Lists workloads (private API key).</summary>
    public Task<Page<JsonNode>> SearchWorkloadsAsync(SearchWorkloadsParams? parameters = null, CancellationToken ct = default)
    {
        var p = parameters ?? new SearchWorkloadsParams();
        var q = new Query()
            .Set("search", p.Search)
            .Set("include_archived", p.IncludeArchived)
            .Set("include_system", p.IncludeSystem)
            .Set("include_templates", p.IncludeTemplates);
        TemplateService.Metrics(q, p.Metrics).Set("page", p.Page).Set("per", p.Per);
        return ListPageAsync(q.AppendTo(ApiEndpoint), "Workload", p.Page, p.Per, ct);
    }

    /// <summary>Creates or updates a workload by key (private API key); null on a dry run.</summary>
    public Task<UpsertResult?> UpsertAsync(UpsertWorkloadParams parameters, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var body = new JsonObject();
        if (parameters.Name is not null) body["name"] = parameters.Name;
        if (parameters.Description is not null)
        {
            var problem = EntityKeys.DescriptionProblem(parameters.Description);
            if (problem is not null) throw new ArgumentException("Workload upsert: description " + problem);
            body["description"] = parameters.Description;
        }
        if (parameters.Reporter is not null) body["reporter"] = parameters.Reporter;
        return TemplateService.ToResult(PutByKeyAsync(parameters.Key, body, "Workload", ct));
    }
}

/// <summary>Files referenced in captured sessions (<c>/api/v2/llm_references</c>), last 90 days.</summary>
public sealed class LlmReferenceService : BaseService
{
    /// <summary>Creates the service.</summary>
    public LlmReferenceService(ServiceConfig config) : base(config, "/api/v2/llm_references") { }

    /// <summary>One row per distinct file path, ranked by <c>reference_count</c> (private API key).</summary>
    public Task<Page<JsonNode>> SearchReferencedFilesAsync(SearchReferencedFilesParams? parameters = null, CancellationToken ct = default)
    {
        var p = parameters ?? new SearchReferencedFilesParams();
        var q = new Query()
            .Set("q[file_path_cont]", p.FilePathContains)
            .Set("q[created_at_gteq]", p.CreatedAtGteq)
            .Set("q[created_at_lteq]", p.CreatedAtLteq)
            .Set("page", p.Page)
            .Set("per", p.Per);
        return ListPageAsync(q.AppendTo(ApiEndpoint), "Referenced file", p.Page, p.Per, ct);
    }

    /// <summary>Raw rows for one exact file path, newest first (private API key).</summary>
    public Task<Page<JsonNode>> ListReferencedFileSessionsAsync(ListReferencedFileSessionsParams parameters, CancellationToken ct = default)
    {
        if (parameters?.FilePath is null) throw new ArgumentException("listReferencedFileSessions: filePath must be a string");
        var q = new Query().Set("file_path", parameters.FilePath).Set("page", parameters.Page).Set("per", parameters.Per);
        return ListPageAsync(q.AppendTo(ApiEndpoint + "/sessions"), "Referenced file session", parameters.Page, parameters.Per, ct);
    }
}

/// <summary>
/// The Coolhand help center (<c>/api/v2/public_content</c>): readable with no API key. A key (the
/// config's, else <c>COOLHAND_API_KEY</c>) lifts the anonymous limit of 30 requests per minute per IP;
/// pass an empty key to stay anonymous.
/// </summary>
public sealed class HelpCenterDocsService : BaseService
{
    /// <summary>Anonymous unless <c>COOLHAND_API_KEY</c> is set.</summary>
    public HelpCenterDocsService() : this(new ServiceConfig()) { }

    /// <summary>Creates the service.</summary>
    public HelpCenterDocsService(ServiceConfig config) : base(WithEnvKey(config), "/api/v2/public_content", allowAnonymous: true) { }

    private static ServiceConfig WithEnvKey(ServiceConfig config) =>
        config with { ApiKey = config.ApiKey ?? Environment.GetEnvironmentVariable("COOLHAND_API_KEY") ?? "" };

    /// <summary>Searches help articles; with a <c>Category</c>, within that section.</summary>
    public Task<Page<JsonNode>> SearchHelpArticlesAsync(SearchHelpArticlesParams? parameters = null, CancellationToken ct = default)
    {
        var p = parameters ?? new SearchHelpArticlesParams();
        var query = p.Query is null || JsText.Trim(p.Query).Length == 0 ? null : JsText.Trim(p.Query);
        var category = p.Category is null ? null : JsText.Trim(p.Category);
        var q = new Query();
        if (!string.IsNullOrEmpty(category))
        {
            q.Set("q[help_category_slug_eq]", category).Set("q[full_text]", query);
        }
        else
        {
            q.Set("q", query);
        }
        q.Set("page", p.Page).Set("per_page", p.PerPage);
        return ListPageAsync(q.AppendTo(ApiEndpoint), "Help center", p.Page, p.PerPage, ct);
    }

    /// <summary>One article by slug, with its markdown <c>body</c> and <c>toc</c>.</summary>
    public Task<JsonNode> GetHelpArticleAsync(string slug, CancellationToken ct = default) =>
        GetJsonAsync(BuildResourceUrl(slug, "getHelpArticle: slug must be a non-empty string"), "Help center", ct);

    /// <summary>The help center sections; a section's <c>slug</c> is the <c>Category</c> filter.</summary>
    public async Task<IReadOnlyList<JsonNode>> ListHelpCategoriesAsync(CancellationToken ct = default) =>
        Items(await GetJsonAsync(ApiEndpoint + "/categories", "Help center", ct).ConfigureAwait(false), "Help center");
}

/// <summary>
/// Experiments (A/B tests) at <c>/api/v2/experiments</c>: list, show (by hashid or by key), register and
/// update with the <b>private</b> key, throwing on failure like the other read services; plus
/// <see cref="ExperimentStatusAsync"/>, which works with the ingest key and never throws.
/// </summary>
public sealed class ExperimentService : BaseService
{
    // The server answers the status read with Cache-Control: max-age=60, private.
    private const long StatusCacheTtlMs = 60_000;
    // Short, so a blip, or an experiment this process has just reported, isn't unknown for a minute.
    private const long FailedStatusCacheTtlMs = 5_000;

    private sealed class StatusEntry
    {
        public long ExpiresAt;
        public Task<ExperimentStatusInfo?> Status = Task.FromResult<ExperimentStatusInfo?>(null);
    }

    private readonly object _statusLock = new();
    private readonly Dictionary<string, StatusEntry> _statusCache = new(StringComparer.Ordinal);

    /// <summary>Milliseconds on a monotonic clock; replaceable in tests.</summary>
    internal Func<long> NowMs { get; set; } = () => Environment.TickCount64;

    /// <summary>How long a status read waits (or the request timeout, if lower); replaceable in tests.</summary>
    // Callers wait on the status before an assignment, so a hung API must cost them seconds, not 30.
    internal TimeSpan StatusTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Creates the service.</summary>
    public ExperimentService(ServiceConfig config) : base(config, "/api/v2/experiments") { }

    /// <summary>
    /// Lists the client's experiments, newest first, detected and registered alike (private API key).
    /// Pagination is read from the <c>X-Page</c>/<c>X-Per-Page</c>/<c>X-Total-Count</c>/<c>X-Total-Pages</c> headers.
    /// </summary>
    /// <exception cref="CoolhandHttpException">401 for a missing, invalid or public key; 422 for an unknown status, origin or kind.</exception>
    public async Task<Page<Experiment>> ListExperimentsAsync(ListExperimentsParams? parameters = null, CancellationToken ct = default)
    {
        var p = parameters ?? new ListExperimentsParams();
        var q = new Query()
            .Set("status", p.Status)
            .Set("origin", p.Origin)
            .Set("kind", p.Kind)
            .Set("workload_id", p.WorkloadId)
            .Set("q", p.Q)
            .Set("page", p.Page)
            .Set("per", p.Per);
        var page = await ListPageAsync(q.AppendTo(ApiEndpoint), "Experiment", p.Page, p.Per, ct).ConfigureAwait(false);
        return new Page<Experiment>(page.Items.Select(Experiment.FromJson).ToList(), page.Pagination);
    }

    /// <summary>One experiment by hashid, with its last evaluation (<c>Result</c>) and <c>Revisions</c> (private API key).</summary>
    /// <exception cref="ArgumentException">If <paramref name="id"/> is blank or a dot-segment.</exception>
    /// <exception cref="CoolhandHttpException">404 for an unknown id or another client's.</exception>
    public Task<Experiment> GetExperimentAsync(string id, CancellationToken ct = default) =>
        GetExperimentAtAsync(BuildResourceUrl(id, "getExperiment: id must be a non-empty string"), ct);

    /// <summary>
    /// One experiment by the key it was registered with (private API key); the same body as
    /// <see cref="GetExperimentAsync"/>. Each <c>/</c>-separated part of the key is encoded on its own.
    /// </summary>
    /// <exception cref="ArgumentException">If <paramref name="key"/> is blank or has an empty, <c>.</c> or <c>..</c> part.</exception>
    /// <exception cref="CoolhandHttpException">404 for an unknown key.</exception>
    public Task<Experiment> GetExperimentByKeyAsync(string key, CancellationToken ct = default) =>
        GetExperimentAtAsync(ByKeyUrl(key, "getExperimentByKey"), ct);

    private async Task<Experiment> GetExperimentAtAsync(string url, CancellationToken ct) =>
        Experiment.FromJson(await GetJsonAsync(url, "Experiment", ct).ConfigureAwait(false));

    /// <summary>Registers an A/B test for Coolhand to score nightly (private API key). Null on a dry run, which sends nothing.</summary>
    /// <exception cref="ArgumentNullException">If <paramref name="parameters"/> is null.</exception>
    /// <exception cref="ArgumentException">If <c>Arms</c> is null or holds a null arm (checked on a dry run too).</exception>
    /// <exception cref="CoolhandHttpException">422 (<c>{"errors": {field: [messages]}}</c>) for an invalid or taken key, a bad arm set or too many running tests.</exception>
    public Task<Experiment?> RegisterExperimentAsync(RegisterExperimentParams parameters, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (parameters.Arms is null || parameters.Arms.Any(arm => arm is null))
        {
            throw new ArgumentException("registerExperiment: arms must be a list of arms");
        }
        var body = new JsonObject { ["key"] = parameters.Key, ["name"] = parameters.Name };
        if (parameters.Hypothesis is not null) body["hypothesis"] = parameters.Hypothesis;
        if (parameters.Kind is not null) body["kind"] = parameters.Kind;
        if (parameters.PrimaryMetric is not null) body["primary_metric"] = parameters.PrimaryMetric;
        if (parameters.StartedAt is not null) body["started_at"] = ToTimestampParam(parameters.StartedAt);
        body["evaluate_at"] = ToTimestampParam(parameters.EvaluateAt);
        if (parameters.WorkloadId is not null) body["workload_id"] = parameters.WorkloadId;
        body["arms"] = new JsonArray(parameters.Arms.Select(arm => (JsonNode)arm.ToJson()).ToArray());
        if (DryRun)
        {
            Log.Info("🚫 DRY RUN: Skipping registerExperiment for key \"" + parameters.Key + "\"");
            return Task.FromResult<Experiment?>(null);
        }
        return SendExperimentAsync(HttpMethod.Post, ApiEndpoint, body, ct);
    }

    /// <summary>
    /// Changes an experiment's name, hypothesis, <c>evaluate_at</c> or <c>primary_metric</c>, or ends it with
    /// <c>Status</c> <c>concluded</c> or <c>cancelled</c> (private API key). Only the fields given are sent.
    /// Null on a dry run, which sends nothing.
    /// </summary>
    /// <exception cref="ArgumentException">If <paramref name="id"/> is blank or a dot-segment, or <paramref name="parameters"/> sets no field (checked on a dry run too).</exception>
    /// <exception cref="ArgumentNullException">If <paramref name="parameters"/> is null.</exception>
    /// <exception cref="CoolhandHttpException">422 for reopening an ended test or an invalid field; 404 for an unknown id.</exception>
    public Task<Experiment?> UpdateExperimentAsync(string id, UpdateExperimentParams parameters, CancellationToken ct = default)
    {
        var url = BuildResourceUrl(id, "updateExperiment: id must be a non-empty string");
        ArgumentNullException.ThrowIfNull(parameters);
        var body = new JsonObject();
        if (parameters.Name is not null) body["name"] = parameters.Name;
        if (parameters.Hypothesis is not null) body["hypothesis"] = parameters.Hypothesis;
        if (parameters.PrimaryMetric is not null) body["primary_metric"] = parameters.PrimaryMetric;
        if (parameters.EvaluateAt is not null) body["evaluate_at"] = ToTimestampParam(parameters.EvaluateAt);
        if (parameters.Status is not null) body["status"] = parameters.Status;
        // The server answers an empty experiment object with a 400, not a 422 naming a field.
        if (body.Count == 0) throw new ArgumentException("updateExperiment: parameters must set at least one field");
        if (DryRun)
        {
            Log.Info("🚫 DRY RUN: Skipping updateExperiment for experiment " + id);
            return Task.FromResult<Experiment?>(null);
        }
        return SendExperimentAsync(HttpMethod.Patch, url, body, ct);
    }

    private async Task<Experiment?> SendExperimentAsync(HttpMethod method, string url, JsonObject experiment, CancellationToken ct)
    {
        var sent = Experiment.FromJson((await SendJsonAsync(method, url, new JsonObject { ["experiment"] = experiment }, "Experiment", ct).ConfigureAwait(false)).Body);
        // A write from this process must not be answered from a status read cached before it.
        if (sent.Key is { } key)
        {
            lock (_statusLock) _statusCache.Remove(key);
        }
        return sent;
    }

    /// <summary>
    /// Whether an experiment, and each of its fingerprints, should still run
    /// (<c>GET /api/v2/experiments/by_key/{key}</c>). Works with the ingest key, which reads only experiments
    /// Squishling reported, as well as the private key. Each answer is cached per key for 60 seconds (a 404 or
    /// failure for 5), and concurrent calls for one key share a request, which gives up after 5 seconds (or
    /// the request timeout, if lower). A successful register or update through this service clears the cached
    /// answer for that key.
    /// </summary>
    /// <returns>The status, or null for an unknown key, an unusable key, any error or a timeout. Never throws,
    /// except <see cref="OperationCanceledException"/> when <paramref name="ct"/> is cancelled (the shared request goes on).</returns>
    public Task<ExperimentStatusInfo?> ExperimentStatusAsync(string key, CancellationToken ct = default)
    {
        Task<ExperimentStatusInfo?> status;
        lock (_statusLock)
        {
            var now = NowMs();
            var cacheKey = key ?? "";
            if (_statusCache.TryGetValue(cacheKey, out var cached) && cached.ExpiresAt > now)
            {
                status = cached.Status;
            }
            else
            {
                foreach (var stale in _statusCache.Where(pair => pair.Value.ExpiresAt <= now).Select(pair => pair.Key).ToList())
                {
                    _statusCache.Remove(stale);
                }
                var entry = new StatusEntry { ExpiresAt = now + StatusCacheTtlMs };
                _statusCache[cacheKey] = entry;
                entry.Status = RunDetached(() => FetchStatusAsync(key, entry));
                status = entry.Status;
            }
        }
        return ct.CanBeCanceled ? status.WaitAsync(ct) : status;
    }

    private async Task<ExperimentStatusInfo?> FetchStatusAsync(string? key, StatusEntry entry)
    {
        try
        {
            var timeout = RequestTimeout < StatusTimeout ? RequestTimeout : StatusTimeout;
            var body = await GetJsonAsync(ByKeyUrl(key, "experimentStatus"), "Experiment", CancellationToken.None, timeout).ConfigureAwait(false);
            if (ExperimentStatusInfo.FromJson(body) is { } status) return status;
            WarnUnlessSilent("experimentStatus(\"" + key + "\"): unexpected response shape");
        }
        catch (CoolhandHttpException e) when (e.StatusCode == 404)
        {
            // The normal answer for an experiment the server doesn't know (yet).
        }
        catch (Exception e)
        {
            WarnUnlessSilent("experimentStatus(\"" + key + "\") failed: " + DescribeError(e));
        }
        lock (_statusLock)
        {
            entry.ExpiresAt = Math.Min(entry.ExpiresAt, NowMs() + FailedStatusCacheTtlMs);
        }
        return null;
    }
}
