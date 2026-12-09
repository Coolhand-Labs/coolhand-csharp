using System.Text.Json.Nodes;
using CoolhandLabs.Internal;

namespace CoolhandLabs.Models;

/// <summary>Filters for <c>ListExperimentsAsync</c>. An unknown enum value is a 422.</summary>
public sealed record ListExperimentsParams
{
    /// <summary><c>running</c>, <c>concluded</c> or <c>cancelled</c>.</summary>
    public string? Status { get; init; }
    /// <summary><c>detected</c>, <c>bakeoff</c>, <c>api</c>, <c>admin</c> or <c>squishling</c>.</summary>
    public string? Origin { get; init; }
    /// <summary><c>model</c>, <c>temperature</c>, <c>provider</c>, <c>mixed</c>, <c>prompt</c>, <c>bakeoff</c> or <c>custom</c>.</summary>
    public string? Kind { get; init; }
    /// <summary>Workload hashid.</summary>
    public string? WorkloadId { get; init; }
    /// <summary>Case-insensitive substring of the experiment's key or name; blank is ignored.</summary>
    public string? Q { get; init; }
    /// <summary>Page number.</summary>
    public int? Page { get; init; }
    /// <summary>Page size (at most 100, default 25).</summary>
    public int? Per { get; init; }
}

/// <summary>One arm of <see cref="RegisterExperimentParams"/>.</summary>
/// <param name="Key">The arm's key, unique within the experiment.</param>
/// <param name="Role"><c>champion</c> (exactly one) or <c>challenger</c>.</param>
public sealed record RegisterExperimentArm(string Key, string Role)
{
    /// <summary>Display name.</summary>
    public string? Name { get; init; }
    /// <summary>Score this arm on a template's traffic, by hashid. With neither this nor <see cref="TemplateExternalKey"/>, it is scored on tagged logs.</summary>
    public string? TemplateId { get; init; }
    /// <summary>Score this arm on a template's traffic, by the template's key.</summary>
    public string? TemplateExternalKey { get; init; }

    internal JsonObject ToJson()
    {
        var obj = new JsonObject { ["key"] = Key, ["role"] = Role };
        if (Name is not null) obj["name"] = Name;
        if (TemplateId is not null) obj["template_id"] = TemplateId;
        if (TemplateExternalKey is not null) obj["template_external_key"] = TemplateExternalKey;
        return obj;
    }
}

/// <summary>The body of <c>RegisterExperimentAsync</c> (<c>POST /api/v2/experiments</c>); only the fields given are sent.</summary>
/// <param name="Key">At most 255 characters of letters, digits and <c>_.:#/?!-</c>, not starting with <c>auto-</c>.</param>
/// <param name="Name">Display name.</param>
/// <param name="EvaluateAt">When the test concludes (sent as ISO-8601 UTC).</param>
/// <param name="Arms">2-10 arms, exactly one <c>champion</c>.</param>
public sealed record RegisterExperimentParams(string Key, string Name, DateTimeOffset EvaluateAt, IReadOnlyList<RegisterExperimentArm> Arms)
{
    /// <summary>At most 2000 characters.</summary>
    public string? Hypothesis { get; init; }
    /// <summary><c>model</c>, <c>temperature</c>, <c>provider</c>, <c>mixed</c>, <c>prompt</c> or <c>custom</c> (the default).</summary>
    public string? Kind { get; init; }
    /// <summary><c>correctness_pass_rate</c> (the default), <c>feedback</c>, <c>failures</c>, <c>correctness_score</c>, <c>cost</c> or <c>latency</c>.</summary>
    public string? PrimaryMetric { get; init; }
    /// <summary>When traffic starts counting (default: now).</summary>
    public DateTimeOffset? StartedAt { get; init; }
    /// <summary>Workload hashid.</summary>
    public string? WorkloadId { get; init; }
}

/// <summary>The body of <c>UpdateExperimentAsync</c> (<c>PATCH /api/v2/experiments/{id}</c>); only the fields given are sent.</summary>
public sealed record UpdateExperimentParams
{
    /// <summary>Display name.</summary>
    public string? Name { get; init; }
    /// <summary>Hypothesis.</summary>
    public string? Hypothesis { get; init; }
    /// <summary>The metric that decides the winner (re-scores a running test).</summary>
    public string? PrimaryMetric { get; init; }
    /// <summary>When the test concludes (running tests only).</summary>
    public DateTimeOffset? EvaluateAt { get; init; }
    /// <summary><c>concluded</c> or <c>cancelled</c> to end a running test; an ended test can't be reopened.</summary>
    public string? Status { get; init; }
}

/// <summary>What one metric of <see cref="ExperimentArmLive"/> counted.</summary>
/// <param name="N">Calls counted: successful ones with a price (cost) or a latency.</param>
/// <param name="Total">Sum over those calls, or null when there are none.</param>
/// <param name="Mean">Mean over those calls, or null when there are none.</param>
/// <param name="Coverage">Share (0 to 1) of the arm's successful calls that carry the value, so a gap in what was captured shows
/// here; null when there are no successful calls.</param>
public sealed record ExperimentLiveStat(long N, double? Total, double? Mean, double? Coverage)
{
    internal static ExperimentLiveStat? FromJson(JsonNode? node)
    {
        if (node is not JsonObject o || ExperimentArmLive.Integer(o["n"]) is not { } n) return null;
        return new ExperimentLiveStat(n, ExperimentArmLive.Number(o["total"]), ExperimentArmLive.Number(o["mean"]), ExperimentArmLive.Number(o["coverage"]));
    }
}

/// <summary>
/// An arm's traffic so far, counted from its logs the way the next score will count them. Only the experiment detail
/// carries it (<see cref="ExperimentArm.Live"/>), not the list. Timestamps are ISO-8601 UTC strings.
/// </summary>
/// <param name="AsOf">When this was computed.</param>
/// <param name="Exposures">Exposures Squishling reported for the arm; null unless the experiment comes from Squishling, and 0 means
/// registered but none received yet.</param>
/// <param name="FirstExposureAt">When the first exposure arrived, or null.</param>
/// <param name="LatestExposureAt">When the latest exposure arrived, or null.</param>
/// <param name="Calls">The arm's logs as the score counts them: inside the window, or a bakeoff's whole sample.</param>
/// <param name="Failures">How many of those failed.</param>
/// <param name="Cost">Cost per call.</param>
/// <param name="LatencyMs">Latency per call, in milliseconds.</param>
public sealed record ExperimentArmLive(string AsOf, long? Exposures, string? FirstExposureAt, string? LatestExposureAt, long Calls,
    long Failures, ExperimentLiveStat Cost, ExperimentLiveStat LatencyMs)
{
    internal static long? Integer(JsonNode? node) => Number(node) is { } d && d == Math.Floor(d) && Math.Abs(d) < long.MaxValue ? (long)d : null;

    internal static double? Number(JsonNode? node) => node is JsonValue v && Json.IsNumber(v) ? v.GetValue<double>() : null;

    /// <summary>The live object, or null if <paramref name="node"/> is absent or lacks one of its required fields.</summary>
    internal static ExperimentArmLive? FromJson(JsonNode? node)
    {
        if (node is not JsonObject o || Json.AsString(o["as_of"]) is not { } asOf) return null;
        if (Integer(o["calls"]) is not { } calls || Integer(o["failures"]) is not { } failures) return null;
        if (ExperimentLiveStat.FromJson(o["cost"]) is not { } cost || ExperimentLiveStat.FromJson(o["latency_ms"]) is not { } latency) return null;
        return new ExperimentArmLive(asOf, Integer(o["exposures"]), Json.AsString(o["first_exposure_at"]), Json.AsString(o["latest_exposure_at"]),
            calls, failures, cost, latency);
    }
}

/// <summary>One arm of an <see cref="Experiment"/>.</summary>
/// <param name="Key">The arm's key, unique within the experiment.</param>
/// <param name="Name">Display name.</param>
/// <param name="Role"><c>champion</c> or <c>challenger</c>.</param>
/// <param name="ArmType"><c>template</c>, <c>metadata_tag</c>, <c>bakeoff_champion</c> or <c>bakeoff_challenger</c>.</param>
/// <param name="TemplateId">Hashid of the template whose traffic is this arm, or null.</param>
/// <param name="Declared">For an arm scored on tagged logs, the tag to declare on each of its calls
/// (<c>DeclaredContext.Experiment</c>); otherwise null.</param>
public sealed record ExperimentArm(string? Key, string? Name, string? Role, string? ArmType, string? TemplateId, DeclaredExperiment? Declared)
{
    /// <summary>The arm's traffic so far; on the detail view only (a single experiment, or what register and update return), null in a list.</summary>
    public ExperimentArmLive? Live { get; init; }

    internal static ExperimentArm FromJson(JsonNode? node)
    {
        var tag = node is JsonObject o && o["declared"] is JsonObject d ? d["experiment"] : null;
        var key = Json.Text(tag, "key");
        var arm = Json.Text(tag, "arm");
        return new ExperimentArm(Json.Text(node, "key"), Json.Text(node, "name"), Json.Text(node, "role"), Json.Text(node, "arm_type"),
            Json.Text(node, "template_id"), key is null || arm is null ? null : new DeclaredExperiment(key, arm))
        {
            Live = node is JsonObject armObject ? ExperimentArmLive.FromJson(armObject["live"]) : null,
        };
    }
}

/// <summary>One challenger of a Squishling experiment, per fingerprint.</summary>
/// <param name="Fingerprint">The challenger's fingerprint.</param>
/// <param name="Status"><c>running</c>, <c>concluded</c> or <c>cancelled</c> (in an <see cref="Experiment"/>, any status the server sends).</param>
/// <param name="TrafficPercent">The challenger's latest share of traffic, or null.</param>
/// <param name="RegisteredAt">The first registration's <c>sent_at</c>; null until one arrives.</param>
/// <param name="EndedAt">When it ended, or null.</param>
public sealed record ExperimentRevision(string Fingerprint, string Status, double? TrafficPercent, string? RegisteredAt, string? EndedAt)
{
    private static readonly string[] Statuses = { "running", "concluded", "cancelled" };

    internal static bool IsStatus(string? value) => value is not null && Statuses.Contains(value);

    /// <summary>
    /// A revision, or null if <paramref name="node"/> has no string fingerprint or status, or, with
    /// <paramref name="knownStatusOnly"/>, a status other than the three above.
    /// </summary>
    internal static ExperimentRevision? FromJson(JsonNode? node, bool knownStatusOnly)
    {
        if (node is not JsonObject o || Json.AsString(o["fingerprint"]) is not { } fingerprint) return null;
        if (Json.AsString(o["status"]) is not { } status || (knownStatusOnly && !IsStatus(status))) return null;
        var traffic = o["traffic_percent"] is JsonValue v && Json.IsNumber(v) ? v.GetValue<double>() : (double?)null;
        return new ExperimentRevision(fingerprint, status, traffic, Json.AsString(o["registered_at"]), Json.AsString(o["ended_at"]));
    }

    /// <summary>Every revision in <paramref name="node"/>, or null if any of them is malformed or has an unknown status.</summary>
    internal static IReadOnlyList<ExperimentRevision>? ListFromJson(JsonNode? node)
    {
        var revisions = new List<ExperimentRevision>();
        foreach (var entry in node as JsonArray ?? new JsonArray())
        {
            if (FromJson(entry, knownStatusOnly: true) is not { } revision) return null;
            revisions.Add(revision);
        }
        return revisions;
    }
}

/// <summary>
/// An experiment (A/B test). Timestamps are ISO-8601 UTC strings; absent or null fields are null.
/// <see cref="Result"/> and <see cref="Revisions"/> come only with a single experiment (null in a list).
/// </summary>
/// <param name="Id">Experiment hashid.</param>
/// <param name="Key">Your key for the experiment, unique within the client.</param>
/// <param name="Name">Display name.</param>
/// <param name="Hypothesis">Hypothesis, or null.</param>
/// <param name="Kind"><c>model</c>, <c>temperature</c>, <c>provider</c>, <c>mixed</c>, <c>prompt</c>, <c>bakeoff</c> or <c>custom</c>.</param>
/// <param name="Origin"><c>detected</c>, <c>bakeoff</c>, <c>api</c>, <c>admin</c> or <c>squishling</c>.</param>
/// <param name="Status"><c>running</c>, <c>concluded</c> or <c>cancelled</c>.</param>
/// <param name="PrimaryMetric">The metric that decides the winner.</param>
/// <param name="WorkloadId">Workload hashid, or null.</param>
/// <param name="StartedAt">When traffic started counting.</param>
/// <param name="EvaluateAt">When the test concludes.</param>
/// <param name="EndedAt">When it ended, or null.</param>
/// <param name="EvaluatedAt">When it was last scored, or null.</param>
/// <param name="Verdict"><c>winner</c>, <c>equivalent</c>, <c>inconclusive</c> or null.</param>
/// <param name="RecommendedArmKey">The arm to keep, or null.</param>
/// <param name="Arms">The arms.</param>
/// <param name="Result">The last evaluation (free-form: its <c>window</c> and per-metric <c>metrics</c>).</param>
/// <param name="Revisions">A Squishling experiment's challengers, one per fingerprint, oldest first (empty for other experiments).</param>
/// <param name="Raw">The full JSON.</param>
public sealed record Experiment(
    string? Id,
    string? Key,
    string? Name,
    string? Hypothesis,
    string? Kind,
    string? Origin,
    string? Status,
    string? PrimaryMetric,
    string? WorkloadId,
    string? StartedAt,
    string? EvaluateAt,
    string? EndedAt,
    string? EvaluatedAt,
    string? Verdict,
    string? RecommendedArmKey,
    IReadOnlyList<ExperimentArm> Arms,
    JsonObject? Result,
    IReadOnlyList<ExperimentRevision>? Revisions,
    JsonNode Raw)
{
    /// <summary>Reads an experiment from its JSON.</summary>
    public static Experiment FromJson(JsonNode node)
    {
        var obj = node as JsonObject;
        return new Experiment(
            Json.Text(node, "id"),
            Json.Text(node, "key"),
            Json.Text(node, "name"),
            Json.Text(node, "hypothesis"),
            Json.Text(node, "kind"),
            Json.Text(node, "origin"),
            Json.Text(node, "status"),
            Json.Text(node, "primary_metric"),
            Json.Text(node, "workload_id"),
            Json.Text(node, "started_at"),
            Json.Text(node, "evaluate_at"),
            Json.Text(node, "ended_at"),
            Json.Text(node, "evaluated_at"),
            Json.Text(node, "verdict"),
            Json.Text(node, "recommended_arm_key"),
            (obj?["arms"] as JsonArray ?? new JsonArray()).Select(ExperimentArm.FromJson).ToList(),
            obj?["result"]?.DeepClone() as JsonObject,
            obj?["revisions"] is JsonArray revisions
                ? revisions.Select(r => ExperimentRevision.FromJson(r, knownStatusOnly: false)).OfType<ExperimentRevision>().ToList()
                : null,
            node);
    }
}

/// <summary>
/// Whether an experiment, and each of its fingerprints, should still run: what
/// <c>GET /api/v2/experiments/by_key/{key}</c> returns for the ingest key, and a subset of
/// <see cref="Experiment"/>, so it reads the same whichever key the SDK holds.
/// </summary>
/// <param name="Key">The experiment's key.</param>
/// <param name="Status"><c>running</c>, <c>concluded</c> or <c>cancelled</c>.</param>
/// <param name="StartedAt">When traffic started counting.</param>
/// <param name="EvaluateAt">When the test concludes.</param>
/// <param name="EndedAt">When it ended, or null.</param>
/// <param name="Revisions">Each fingerprint's own status, oldest first.</param>
public sealed record ExperimentStatusInfo(string Key, string Status, string StartedAt, string EvaluateAt, string? EndedAt,
    IReadOnlyList<ExperimentRevision> Revisions)
{
    /// <summary>The status fields of either body, or null if <paramref name="node"/> isn't one.</summary>
    internal static ExperimentStatusInfo? FromJson(JsonNode? node)
    {
        if (node is not JsonObject o || Json.AsString(o["key"]) is not { } key) return null;
        if (Json.AsString(o["status"]) is not { } status || !ExperimentRevision.IsStatus(status)) return null;
        if (Json.AsString(o["started_at"]) is not { } startedAt || Json.AsString(o["evaluate_at"]) is not { } evaluateAt) return null;
        if (ExperimentRevision.ListFromJson(o["revisions"]) is not { } revisions) return null;
        return new ExperimentStatusInfo(key, status, startedAt, evaluateAt, Json.AsString(o["ended_at"]), revisions);
    }
}
