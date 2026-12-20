using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CoolhandLabs.Internal;
using CoolhandLabs.Models;

namespace CoolhandLabs.Services;

/// <summary>
/// Client files (slide decks, reports, documents) at <c>/api/v2/client_files</c>. Uploading needs the
/// private key; listing, downloading and status changes need a client admin's per-user key.
/// </summary>
public sealed class ClientFileService : BaseService
{
    private static readonly Regex ExtendedFilename =
        new(@"(?:^|[;\s])filename\*\s*=\s*[^']*'[^']*'([^;]+)", RegexOptions.IgnoreCase);
    private static readonly Regex PlainFilename =
        new(@"(?:^|[;\s])filename\s*=\s*(?:""((?:[^""\\]|\\.)*)""|([^;]+))", RegexOptions.IgnoreCase);
    private static readonly Regex BackslashEscape = new(@"\\(.)", RegexOptions.Singleline);

    /// <summary>Creates the service.</summary>
    public ClientFileService(ServiceConfig config) : base(config, "/api/v2/client_files") { }

    private static bool HasBracketOrControlChar(string key) => key.Any(c => c is '[' or ']' || c < 0x20 || c == 0x7f);

    internal static string? FilenameFromContentDisposition(string? header)
    {
        if (string.IsNullOrEmpty(header)) return null;
        var extended = ExtendedFilename.Match(header);
        if (extended.Success)
        {
            try
            {
                return JsText.Decode(JsText.Trim(extended.Groups[1].Value), false);
            }
            catch (FormatException)
            {
                // fall back to the plain parameter
            }
        }
        var plain = PlainFilename.Match(header);
        if (!plain.Success) return null;
        var value = plain.Groups[1].Success ? BackslashEscape.Replace(plain.Groups[1].Value, "$1") : JsText.Trim(plain.Groups[2].Value);
        return value.Length == 0 ? null : value;
    }

    private sealed class Multipart
    {
        public string Boundary { get; } = "----coolhand-csharp-" + Guid.NewGuid().ToString("N");
        private readonly MemoryStream _out = new();

        public void Field(string name, string value)
        {
            Write("--" + Boundary + "\r\nContent-Disposition: form-data; name=\"" + Escape(name) + "\"\r\n\r\n");
            Write(value);
            Write("\r\n");
        }

        public void File(string name, string filename, byte[] content)
        {
            Write("--" + Boundary + "\r\nContent-Disposition: form-data; name=\"" + Escape(name) + "\"; filename=\""
                  + Escape(filename) + "\"\r\nContent-Type: application/octet-stream\r\n\r\n");
            _out.Write(content, 0, content.Length);
            Write("\r\n");
        }

        public byte[] Finish()
        {
            Write("--" + Boundary + "--\r\n");
            return _out.ToArray();
        }

        private static string Escape(string s) => s.Replace("\r", "%0D").Replace("\n", "%0A").Replace("\"", "%22");

        private void Write(string s)
        {
            var bytes = Encoding.UTF8.GetBytes(s);
            _out.Write(bytes, 0, bytes.Length);
        }
    }

    /// <summary>
    /// Uploads a file (always as <c>draft</c>; private API key). Never throws for API or network
    /// failures: resolves to null instead, and on a dry run.
    /// </summary>
    /// <exception cref="ArgumentException">For a metadata key that is empty or contains brackets or control characters.</exception>
    public Task<ClientFile?> CreateClientFileAsync(ClientFileUpload payload, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var form = new Multipart();
        form.Field("client_file[name]", payload.Name);
        if (!string.IsNullOrEmpty(payload.FileType)) form.Field("client_file[file_type]", payload.FileType);
        if (!string.IsNullOrEmpty(payload.Description)) form.Field("client_file[description]", payload.Description);
        form.File("client_file[file]", payload.Filename, payload.File);
        if (payload.Metadata is not null)
        {
            foreach (var pair in payload.Metadata)
            {
                if (string.IsNullOrEmpty(pair.Key) || HasBracketOrControlChar(pair.Key))
                {
                    throw new ArgumentException("Invalid client file metadata key " + Json.Stringify(JsonValue.Create(pair.Key))
                                                + ": keys must be non-empty and must not contain \"[\", \"]\" or control characters");
                }
                form.Field("client_file[metadata][" + pair.Key + "]", pair.Value as string ?? Json.Stringify(Json.From(pair.Value)));
            }
        }
        return UploadAsync(form.Finish(), form.Boundary, payload.Name, ct);
    }

    private async Task<ClientFile?> UploadAsync(byte[] body, string boundary, string name, CancellationToken ct)
    {
        var result = await SendMultipartAsync(body, boundary, "✅ Successfully uploaded client file: " + name, ct).ConfigureAwait(false);
        LogSeparator();
        return result is JsonObject obj ? ClientFile.FromJson(obj) : null;
    }

    /// <summary>Lists client files (a client admin's per-user key).</summary>
    public async Task<Page<ClientFile>> ListClientFilesAsync(ListClientFilesParams? parameters = null, CancellationToken ct = default)
    {
        var p = parameters ?? new ListClientFilesParams();
        var q = new Query().Set("status", p.Status).Set("file_type", p.FileType).Set("page", p.Page).Set("per", p.Per);
        var page = await ListPageAsync(q.AppendTo(ApiEndpoint), "Client file", p.Page, p.Per, ct).ConfigureAwait(false);
        return new Page<ClientFile>(page.Items.Select(ClientFile.FromJson).ToList(), page.Pagination);
    }

    /// <summary>The file's raw bytes, never JSON-decoded (a client admin's per-user key).</summary>
    public async Task<DownloadedClientFile> DownloadClientFileAsync(string id, CancellationToken ct = default)
    {
        var url = BuildResourceUrl(id, "downloadClientFile: id must be a non-empty string") + "/content";
        var r = await FetchBytesAsync(NewRequest(HttpMethod.Get, url), "Client file request failed", ct).ConfigureAwait(false);
        return new DownloadedClientFile(r.Bytes, r.Headers.Get("content-type"), FilenameFromContentDisposition(r.Headers.Get("content-disposition")));
    }

    /// <summary>Sets <c>draft</c>, <c>published</c> or <c>archived</c> (a client admin's per-user key); null on a dry run.</summary>
    public async Task<ClientFile?> UpdateClientFileStatusAsync(string id, string status, CancellationToken ct = default)
    {
        var url = BuildResourceUrl(id, "updateClientFileStatus: id must be a non-empty string");
        if (DryRun)
        {
            Log.Info("🚫 DRY RUN: Skipping updateClientFileStatus for client file " + id);
            return null;
        }
        var body = new JsonObject { ["client_file"] = new JsonObject { ["status"] = status } };
        return ClientFile.FromJson((await SendJsonAsync(HttpMethod.Patch, url, body, "Client file", ct).ConfigureAwait(false)).Body);
    }
}

/// <summary>Links feedback to optimizations as evidence (<c>/api/v2/optimizations/:id/feedback_links</c>).</summary>
public sealed class OptimizationFeedbackLinkService : BaseService
{
    internal const int BulkLinkBatchSize = 100;

    /// <summary>Creates the service.</summary>
    public OptimizationFeedbackLinkService(ServiceConfig config) : base(config, "/api/v2/optimizations") { }

    private static void AssertId(string? id, string message)
    {
        if (id is null || JsText.Trim(id).Length == 0 || id is "." or "..") throw new ArgumentException(message);
    }

    private string LinksUrl(string optimizationId, string method)
    {
        AssertId(optimizationId, method + ": optimizationId must be a non-empty string");
        return ApiEndpoint + "/" + JsText.EncodeUriComponent(optimizationId) + "/feedback_links";
    }

    private bool SkipForDryRun(string method, string optimizationId)
    {
        if (!DryRun) return false;
        Log.Info("🚫 DRY RUN: Skipping " + method + " for optimization " + optimizationId);
        return true;
    }

    private async Task<JsonNode> PostLinksAsync(string url, JsonObject payload, CancellationToken ct) =>
        (await SendJsonAsync(HttpMethod.Post, url, payload, "Feedback link", ct).ConfigureAwait(false)).Body;

    /// <summary>Links one feedback to an optimization (private API key), with no note. Null on a dry run.</summary>
    public Task<OptimizationFeedbackLink?> LinkFeedbackAsync(string optimizationId, string feedbackId, CancellationToken ct = default) =>
        LinkAsync(optimizationId, feedbackId, false, null, ct);

    /// <summary>Links one feedback with a note (a null note is sent as JSON null). Null on a dry run.</summary>
    public Task<OptimizationFeedbackLink?> LinkFeedbackAsync(string optimizationId, string feedbackId, string? note, CancellationToken ct = default) =>
        LinkAsync(optimizationId, feedbackId, true, note, ct);

    private Task<OptimizationFeedbackLink?> LinkAsync(string optimizationId, string feedbackId, bool hasNote, string? note, CancellationToken ct)
    {
        AssertId(feedbackId, "linkFeedback: feedbackId must be a non-empty string");
        var url = LinksUrl(optimizationId, "linkFeedback");
        if (SkipForDryRun("linkFeedback", optimizationId)) return Task.FromResult<OptimizationFeedbackLink?>(null);
        var payload = new JsonObject { ["feedback_id"] = feedbackId };
        if (hasNote) payload["note"] = note;
        return PostLinkAsync(url, payload, ct);
    }

    private async Task<OptimizationFeedbackLink?> PostLinkAsync(string url, JsonObject payload, CancellationToken ct) =>
        OptimizationFeedbackLink.FromJson(await PostLinksAsync(url, payload, ct).ConfigureAwait(false));

    /// <summary>Links many feedbacks in batches of 100, merging the counts. Null on a dry run.</summary>
    public Task<BulkLinkFeedbackResult?> BulkLinkFeedbackAsync(string optimizationId, IReadOnlyList<string> feedbackIds, CancellationToken ct = default) =>
        BulkAsync(optimizationId, feedbackIds, false, null, ct);

    /// <summary>Links many feedbacks with a note, in batches of 100. Null on a dry run.</summary>
    public Task<BulkLinkFeedbackResult?> BulkLinkFeedbackAsync(string optimizationId, IReadOnlyList<string> feedbackIds, string? note,
        CancellationToken ct = default) =>
        BulkAsync(optimizationId, feedbackIds, true, note, ct);

    private Task<BulkLinkFeedbackResult?> BulkAsync(string optimizationId, IReadOnlyList<string> feedbackIds, bool hasNote, string? note,
        CancellationToken ct)
    {
        if (feedbackIds is null || feedbackIds.Count == 0) throw new ArgumentException("bulkLinkFeedback: feedbackIds must be a non-empty array");
        foreach (var id in feedbackIds) AssertId(id, "bulkLinkFeedback: every feedback id must be a non-empty string");
        var url = LinksUrl(optimizationId, "bulkLinkFeedback");
        if (SkipForDryRun("bulkLinkFeedback", optimizationId)) return Task.FromResult<BulkLinkFeedbackResult?>(null);
        return RunBatchesAsync(url, feedbackIds, hasNote, note, ct);
    }

    private async Task<BulkLinkFeedbackResult?> RunBatchesAsync(string url, IReadOnlyList<string> feedbackIds, bool hasNote, string? note,
        CancellationToken ct)
    {
        long linked = 0, already = 0, errored = 0;
        var notFound = new List<string>();
        for (var i = 0; i < feedbackIds.Count; i += BulkLinkBatchSize)
        {
            var batch = new JsonArray();
            foreach (var id in feedbackIds.Skip(i).Take(BulkLinkBatchSize)) batch.Add(id);
            var payload = new JsonObject { ["feedback_ids"] = batch };
            if (hasNote) payload["note"] = note;
            var result = await PostLinksAsync(url, payload, ct).ConfigureAwait(false);
            if (result is not JsonObject obj || !Json.IsNumber(obj["linked"]) || !Json.IsNumber(obj["already_linked"])
                || !Json.IsNumber(obj["errored"]) || obj["not_found"] is not JsonArray missing)
            {
                throw new CoolhandException("Feedback link response was not a valid bulk result: " + Excerpt(Json.Stringify(result)));
            }
            linked += obj["linked"]!.GetValue<long>();
            already += obj["already_linked"]!.GetValue<long>();
            errored += obj["errored"]!.GetValue<long>();
            foreach (var n in missing) notFound.Add(n is JsonValue v ? Json.ScalarText(v) ?? "" : Json.Stringify(n));
        }
        return new BulkLinkFeedbackResult(linked, already, errored, notFound);
    }

    /// <summary>Removes a link by the link's hashid (not the feedback's). No-op on a dry run.</summary>
    public Task UnlinkFeedbackAsync(string optimizationId, string linkId, CancellationToken ct = default)
    {
        AssertId(linkId, "unlinkFeedback: linkId must be a non-empty string");
        var url = LinksUrl(optimizationId, "unlinkFeedback") + "/" + JsText.EncodeUriComponent(linkId);
        if (SkipForDryRun("unlinkFeedback", optimizationId)) return Task.CompletedTask;
        var request = NewRequest(HttpMethod.Delete, url);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        return FetchOrThrowAsync(request, "Feedback link request failed", ct);
    }
}

/// <summary>Calls a tool on Coolhand's MCP endpoint (<c>POST /mcp</c>, JSON-RPC 2.0 <c>tools/call</c>).</summary>
public sealed class McpService : BaseService
{
    /// <summary>Creates the service.</summary>
    public McpService(ServiceConfig config) : base(config, "/mcp") { }

    /// <summary>Calls <paramref name="toolName"/> and returns the JSON-RPC <c>result</c>; null on a dry run.</summary>
    /// <exception cref="CoolhandException">On a JSON-RPC error, a tool-level <c>result.error</c>, a network failure or a non-JSON body.</exception>
    /// <exception cref="CoolhandHttpException">On a non-2xx response.</exception>
    public async Task<JsonNode?> McpCallAsync(string toolName, IReadOnlyDictionary<string, object?>? arguments = null, CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = toolName,
                ["arguments"] = Json.From(arguments ?? new Dictionary<string, object?>()),
            },
        };
        if (DryRun)
        {
            if (!Silent)
            {
                Log.Info("🚫 DRY RUN: Skipping MCP call to " + ApiEndpoint);
                Log.Info("🚫 DRY RUN: Would send: " + Json.Pretty(body));
            }
            return null;
        }
        var request = NewRequest(HttpMethod.Post, ApiEndpoint);
        request.Content = JsonBody(body);
        var text = await FetchOrThrowAsync(request, "MCP request failed", ct).ConfigureAwait(false);
        if (!Json.TryParse(text, out var json)) throw new CoolhandException("MCP response was not valid JSON: " + Excerpt(text));
        if (json is not JsonObject obj) throw new CoolhandException("MCP response was not a JSON object: " + Excerpt(text));
        var error = obj["error"];
        if (error is not null && !(error is JsonValue ev && ev.TryGetValue<bool>(out var b) && !b))
        {
            var message = error is JsonObject eo ? eo["message"] : null;
            throw new CoolhandException("MCP error: " + Mask(message is JsonValue mv ? Json.ScalarText(mv) ?? "null" : Json.Stringify(error)));
        }
        var result = obj["result"];
        if (result is JsonObject r && Json.AsString(r["error"]) is { Length: > 0 } toolError) throw new CoolhandException(Mask(toolError));
        return result?.DeepClone();
    }
}

/// <summary>
/// The experiment event reporter: Squishling's registrations, exposures and endings, batched into
/// <c>POST /api/v2/experiment_events</c> with the key the SDK holds (the ingest key is enough). Reach it as
/// <c>Coolhand.Experiments</c>.
/// </summary>
/// <remarks>
/// Each method serializes the event and queues it on the caller's thread, then returns; a background task
/// sends the queue one request at a time, up to 500 events per request, of which at most 50 registrations
/// and endings (the rest wait for the next request), under the 10MB body limit; an event certain to be over
/// the server's 128KB limit is dropped with a warning instead of queued. A network error, 429 or
/// 5xx is retried once after a second (the server dedupes, so a resent batch is safe). A batch dropped
/// after that is logged as an error whatever <c>Silent</c> says; a full queue (10,000 events) and every
/// rejected event are warnings. Nothing is ever thrown. <c>Coolhand.FlushAsync</c> (or disposing the
/// client) waits for the queue, as it does for captured logs.
/// </remarks>
public sealed class ExperimentEventService : BaseService
{
    internal const int MaxEventsPerBatch = 500;
    internal const int MaxRegistrationsAndEndingsPerBatch = 50;
    internal const int DefaultMaxQueuedEvents = 10_000;
    // The server refuses an ingest-key body over 10MB with a 413; stay a little under it.
    internal const int DefaultMaxBatchBytes = 10 * 1024 * 1024 - 1024;
    // The server rejects any one event over 128KB as Rails re-serializes it after stripping control characters,
    // with non-ASCII left raw. A \uXXXX escape written here can be up to 6 bytes longer than the server's copy,
    // and a \b or \f up to 2 longer (EscapeAllowance), so the check drops only events the server would reject.
    internal const int MaxEventBytes = 128 * 1024;
    private const string Envelope = "{\"events\":[]}";

    // Label names the event in a rejection warning, since the server reports only its index in the request.
    private sealed record QueuedEvent(string Json, int Bytes, bool IsRegistrationOrEnding, string Label);

    private readonly object _lock = new();
    private List<QueuedEvent> _queue = new();
    private Task _drain = Task.CompletedTask;
    private bool _draining;
    private bool _warnedFull;

    /// <summary>The delay before the one retry; replaceable in tests.</summary>
    internal TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>The most events the queue holds; replaceable in tests.</summary>
    internal int MaxQueuedEvents { get; set; } = DefaultMaxQueuedEvents;

    /// <summary>The largest request body; replaceable in tests.</summary>
    internal int MaxBatchBytes { get; set; } = DefaultMaxBatchBytes;

    /// <summary>Creates the service.</summary>
    public ExperimentEventService(ServiceConfig config) : base(config, "/api/v2/experiment_events") { }

    /// <summary>Queues an <c>experiment.registered</c> event, sent as given. Never throws.</summary>
    public void Register(JsonObject experimentEvent) => Enqueue("experiment.registered", experimentEvent);

    /// <summary>Queues an <c>experiment.exposure</c> event, sent as given. Never throws.</summary>
    public void Expose(JsonObject experimentEvent) => Enqueue("experiment.exposure", experimentEvent);

    /// <summary>Queues an <c>experiment.ended</c> event, sent as given. Never throws.</summary>
    public void Ended(JsonObject experimentEvent) => Enqueue("experiment.ended", experimentEvent);

    /// <summary>
    /// Waits until every queued event, including ones queued while it waits, has been sent (or dropped),
    /// up to <paramref name="timeout"/>. Never throws, except <see cref="OperationCanceledException"/> when
    /// <paramref name="ct"/> is cancelled (the queue goes on draining).
    /// </summary>
    /// <param name="timeout">
    /// How long to wait. <see cref="Timeout.InfiniteTimeSpan"/> sets no deadline (it waits until the queue drains
    /// or <paramref name="ct"/> is cancelled); any other negative value is treated as zero.
    /// </param>
    /// <param name="ct">Stops the wait early.</param>
    /// <returns>
    /// True if nothing was left pending. False at once when a failed drain left events queued
    /// (they are sent once the next event is queued).
    /// </returns>
    public async Task<bool> FlushAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        using var expiry = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeout != Timeout.InfiniteTimeSpan)
        {
            if (timeout < TimeSpan.Zero) timeout = TimeSpan.Zero;
            if (timeout.TotalMilliseconds < int.MaxValue) expiry.CancelAfter(timeout);
        }
        var expired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = expiry.Token.Register(() => expired.TrySetResult());
        while (true)
        {
            Task drain;
            lock (_lock)
            {
                if (!_draining) return _queue.Count == 0;
                if (_drain.IsCompleted) return false;
                drain = _drain;
            }
            if (await Task.WhenAny(drain, expired.Task).ConfigureAwait(false) != drain)
            {
                ct.ThrowIfCancellationRequested();
                return false;
            }
        }
    }

    /// <summary>True when nothing is queued and no drain is running.</summary>
    internal bool IsIdle
    {
        get
        {
            lock (_lock)
            {
                return !_draining && _queue.Count == 0;
            }
        }
    }

    /// <summary>True when a failed drain left events queued; they wait for the next event to restart it.</summary>
    internal bool IsStranded
    {
        get
        {
            lock (_lock)
            {
                return !_draining && _queue.Count > 0;
            }
        }
    }

    private void Enqueue(string type, JsonObject? experimentEvent)
    {
        try
        {
            var warnFull = false;
            TryEnqueue(type, experimentEvent, ref warnFull);
            if (warnFull) WarnUnlessSilent("experiment event queue is full (" + MaxQueuedEvents + "); dropping new events until it drains");
        }
        catch (Exception e)
        {
            WarnUnlessSilent("dropped an " + type + " event: " + DescribeError(e));
        }
    }

    private void TryEnqueue(string type, JsonObject? experimentEvent, ref bool warnFull)
    {
        var actual = experimentEvent?["type"];
        if (Json.AsString(actual) != type)
        {
            WarnUnlessSilent("dropped an experiment event: expected type \"" + type + "\", got " + (actual is null ? "none" : Json.Stringify(actual)));
            return;
        }
        // Checked before serializing too, so an outage doesn't make every caller serialize an event only to drop it.
        lock (_lock)
        {
            if (IsFull(ref warnFull)) return;
        }
        // Serialized now, so a later change to the caller's object isn't sent and one unserializable
        // event can't sink the batch it would have joined.
        var json = Json.Stringify(experimentEvent);
        var bytes = Encoding.UTF8.GetByteCount(json);
        if (bytes - EscapeAllowance(json) > MaxEventBytes)
        {
            WarnUnlessSilent("dropped an " + type + " event: it is larger than the 128KB event limit");
            return;
        }
        if (bytes + Envelope.Length > MaxBatchBytes)
        {
            WarnUnlessSilent("dropped an " + type + " event: it is larger than the 10MB request limit");
            return;
        }
        var queued = new QueuedEvent(json, bytes, type != "experiment.exposure", Label(type, experimentEvent!));
        lock (_lock)
        {
            if (IsFull(ref warnFull)) return;
            _queue.Add(queued);
            if (_draining) return;
            _draining = true;
            _drain = RunDetached(DrainAsync);
        }
    }

    // Under _lock. Sets warnFull only the first time the queue is found full until it drains.
    private bool IsFull(ref bool warnFull)
    {
        if (_queue.Count < MaxQueuedEvents) return false;
        warnFull = !_warnedFull;
        _warnedFull = true;
        return true;
    }

    // Steps over each escape whole, so the backslash of an escaped backslash can't start another.
    private static int EscapeAllowance(string json)
    {
        var allowance = 0;
        for (var i = json.IndexOf('\\'); i >= 0 && i + 1 < json.Length; i = json.IndexOf('\\', i + 2))
        {
            allowance += json[i + 1] switch { 'u' => 6, 'b' or 'f' => 2, _ => 0 };
        }
        return allowance;
    }

    private static string Label(string type, JsonObject e)
    {
        var id = type == "experiment.exposure" ? "call_id " + (Json.Text(e, "call_id") ?? "none") : "fingerprint " + (Json.Text(e, "fingerprint") ?? "none");
        return type + " for \"" + (Json.Text(e, "experiment_key") ?? "none") + "\" (" + id + ")";
    }

    /// <summary>Runs under the queue lock before each batch is taken; a test seam for a failure escaping the drain.</summary>
    internal Action? BeforeTakeBatch { get; set; }

    private async Task DrainAsync()
    {
        try
        {
            await DrainQueueAsync().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            // Otherwise the queue would stay marked as draining: no later event would start a drain, and every
            // flush would wait out its timeout. What is left is sent once the next event is queued.
            lock (_lock)
            {
                _draining = false;
            }
            Log.Error("❌ Experiment event sending stopped: " + DescribeError(e));
        }
    }

    private async Task DrainQueueAsync()
    {
        while (true)
        {
            List<QueuedEvent> batch;
            lock (_lock)
            {
                if (_queue.Count == 0)
                {
                    _draining = false;
                    return;
                }
                BeforeTakeBatch?.Invoke();
                batch = TakeBatch();
            }
            await SendAsync(batch).ConfigureAwait(false);
        }
    }

    // In queue order, holding registrations and endings past the cap at the front for the next request.
    private List<QueuedEvent> TakeBatch()
    {
        var batch = new List<QueuedEvent>();
        var held = new List<QueuedEvent>();
        var bytes = Envelope.Length;
        var capped = 0;
        var i = 0;
        for (; i < _queue.Count && batch.Count < MaxEventsPerBatch; i++)
        {
            var e = _queue[i];
            if (e.IsRegistrationOrEnding && capped >= MaxRegistrationsAndEndingsPerBatch)
            {
                held.Add(e);
                continue;
            }
            var next = e.Bytes + (batch.Count > 0 ? 1 : 0);
            if (batch.Count > 0 && bytes + next > MaxBatchBytes) break;
            bytes += next;
            if (e.IsRegistrationOrEnding) capped++;
            batch.Add(e);
        }
        held.AddRange(_queue.Skip(i));
        _queue = held;
        if (_queue.Count == 0) _warnedFull = false;
        return batch;
    }

    private static bool IsRetryable(Exception e) => e is not CoolhandHttpException http || http.StatusCode == 429 || http.StatusCode >= 500;

    private async Task SendAsync(List<QueuedEvent> batch)
    {
        if (DryRun)
        {
            Log.Info("🚫 DRY RUN: Skipping " + batch.Count + " experiment event(s)");
            return;
        }
        RawResponse response;
        try
        {
            var body = "{\"events\":[" + string.Join(",", batch.Select(e => e.Json)) + "]}";
            try
            {
                response = await PostAsync(body).ConfigureAwait(false);
            }
            catch (Exception e) when (IsRetryable(e))
            {
                await Task.Delay(RetryDelay).ConfigureAwait(false);
                response = await PostAsync(body).ConfigureAwait(false);
            }
        }
        catch (Exception e)
        {
            // Like a failed log submission, reported whatever Silent says.
            Log.Error("❌ Dropped " + batch.Count + " experiment event(s): " + DescribeError(e));
            return;
        }
        try
        {
            ReportRejected(response.Text, batch);
        }
        catch (Exception e)
        {
            WarnUnlessSilent("sent " + batch.Count + " experiment event(s) but could not read the results: " + DescribeError(e));
        }
    }

    private Task<RawResponse> PostAsync(string body) => SendJsonTextAsync(HttpMethod.Post, ApiEndpoint, body, "Experiment events", CancellationToken.None);

    private void ReportRejected(string text, List<QueuedEvent> batch)
    {
        var results = ParseJsonObject(text, "Experiment events") is JsonObject obj && obj["results"] is JsonArray array ? array : new JsonArray();
        foreach (var result in results)
        {
            if (result is not JsonObject r || Json.AsString(r["status"]) != "rejected") continue;
            var index = r["index"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : -1;
            var label = index >= 0 && index < batch.Count ? batch[index].Label : "experiment event " + Json.Text(r, "index");
            WarnUnlessSilent(label + " was rejected: " + Json.Stringify(r["errors"]));
        }
    }
}
