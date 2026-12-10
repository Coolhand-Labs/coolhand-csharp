using System.Text.Json;
using System.Text.Json.Serialization;
using CoolhandLabs.Internal;

namespace CoolhandLabs.Models;

// Enum-valued fields are plain strings so a value the server adds later (a new kind, metric or
// verdict) never fails deserialization; the values the API defines today are listed in each doc.
// Scalars the definition doesn't require are nullable; lists, maps and Result read as empty, never null.
// ExperimentSummary and ExperimentArmScore stay unsealed only because the detail and score records extend them.
// Extension data binds through an internal ExtensionData (source generation cannot bind it through init) and is
// exposed only as a read-only AdditionalProperties view, so a `with` copy sharing the dictionary is harmless.

/// <summary>An A/B test as <c>GET /api/v2/experiments</c> lists it (no <c>result</c>; see <see cref="ExperimentDetail"/>).</summary>
public record ExperimentSummary
{
    private readonly IReadOnlyList<ExperimentArm> _arms = Array.Empty<ExperimentArm>();

    /// <summary>Experiment hashid.</summary>
    [JsonPropertyName("id")] public string? Id { get; init; }
    /// <summary>Your key for the experiment, unique within the client.</summary>
    [JsonPropertyName("key")] public string? Key { get; init; }
    /// <summary>Display name.</summary>
    [JsonPropertyName("name")] public string? Name { get; init; }
    /// <summary>The hypothesis, if one was given.</summary>
    [JsonPropertyName("hypothesis")] public string? Hypothesis { get; init; }
    /// <summary><c>model</c>, <c>temperature</c>, <c>provider</c>, <c>mixed</c>, <c>prompt</c>, <c>bakeoff</c> or <c>custom</c>.</summary>
    [JsonPropertyName("kind")] public string? Kind { get; init; }
    /// <summary><c>detected</c>, <c>bakeoff</c>, <c>api</c>, <c>admin</c> or <c>squishling</c>.</summary>
    [JsonPropertyName("origin")] public string? Origin { get; init; }
    /// <summary><c>running</c>, <c>concluded</c> or <c>cancelled</c>.</summary>
    [JsonPropertyName("status")] public string? Status { get; init; }
    /// <summary><c>correctness_pass_rate</c>, <c>feedback</c>, <c>failures</c>, <c>correctness_score</c>, <c>cost</c> or <c>latency</c>.</summary>
    [JsonPropertyName("primary_metric")] public string? PrimaryMetric { get; init; }
    /// <summary>Workload hashid, if any.</summary>
    [JsonPropertyName("workload_id")] public string? WorkloadId { get; init; }
    /// <summary>ISO-8601 start time.</summary>
    [JsonPropertyName("started_at")] public string? StartedAt { get; init; }
    /// <summary>ISO-8601 time the experiment is due to be evaluated.</summary>
    [JsonPropertyName("evaluate_at")] public string? EvaluateAt { get; init; }
    /// <summary>ISO-8601 end time; null while running.</summary>
    [JsonPropertyName("ended_at")] public string? EndedAt { get; init; }
    /// <summary>ISO-8601 time of the last evaluation; null until the first.</summary>
    [JsonPropertyName("evaluated_at")] public string? EvaluatedAt { get; init; }
    /// <summary><c>winner</c>, <c>equivalent</c>, <c>inconclusive</c>, or null.</summary>
    [JsonPropertyName("verdict")] public string? Verdict { get; init; }
    /// <summary>The arm the last evaluation recommends, if any.</summary>
    [JsonPropertyName("recommended_arm_key")] public string? RecommendedArmKey { get; init; }

    /// <summary>The champion and challenger arms; empty when the server sends none.</summary>
    [JsonPropertyName("arms")]
    public IReadOnlyList<ExperimentArm> Arms { get => _arms; init => _arms = NullFree.List(value); }

    /// <summary>Fields the server sends that this SDK does not declare, kept so they reach you without an SDK release.</summary>
    [JsonIgnore] public IReadOnlyDictionary<string, JsonElement>? AdditionalProperties => ExtensionData?.AsReadOnly();
    [JsonExtensionData, JsonInclude] internal Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>One experiment from <c>GET /api/v2/experiments/{id}</c>, with its last evaluation.</summary>
public sealed record ExperimentDetail : ExperimentSummary
{
    private readonly ExperimentResult _result = new();
    private readonly IReadOnlyList<ExperimentRevision> _revisions = Array.Empty<ExperimentRevision>();

    /// <summary>
    /// The last evaluation; never null. <see cref="ExperimentResult.Metrics"/> is null until the first has
    /// run, and an absent or null <c>result</c> reads the same as the server's <c>{}</c>.
    /// </summary>
    [JsonPropertyName("result")]
    public ExperimentResult Result { get => _result; init => _result = value ?? new ExperimentResult(); }

    /// <summary>A Squishling experiment's challengers, one per fingerprint, oldest first; empty for other experiments.</summary>
    [JsonPropertyName("revisions")]
    public IReadOnlyList<ExperimentRevision> Revisions { get => _revisions; init => _revisions = NullFree.List(value); }
}

/// <summary>One arm of an experiment.</summary>
public sealed record ExperimentArm
{
    /// <summary>The arm's key, unique within the experiment.</summary>
    [JsonPropertyName("key")] public string? Key { get; init; }
    /// <summary>Display name.</summary>
    [JsonPropertyName("name")] public string? Name { get; init; }
    /// <summary><c>champion</c> or <c>challenger</c>.</summary>
    [JsonPropertyName("role")] public string? Role { get; init; }
    /// <summary><c>template</c>, <c>metadata_tag</c>, <c>bakeoff_champion</c> or <c>bakeoff_challenger</c>.</summary>
    [JsonPropertyName("arm_type")] public string? ArmType { get; init; }
    /// <summary>Hashid of the template whose traffic is this arm, if any.</summary>
    [JsonPropertyName("template_id")] public string? TemplateId { get; init; }
    /// <summary>For an arm scored on tagged logs: send this as <c>declared</c> on each of its logs; otherwise null.</summary>
    [JsonPropertyName("declared")] public ExperimentArmDeclaration? Declared { get; init; }
    /// <summary>Fields the server sends that this SDK does not declare, kept so they reach you without an SDK release.</summary>
    [JsonIgnore] public IReadOnlyDictionary<string, JsonElement>? AdditionalProperties => ExtensionData?.AsReadOnly();
    [JsonExtensionData, JsonInclude] internal Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>The <c>declared</c> value that tags a log as traffic for one arm.</summary>
public sealed record ExperimentArmDeclaration
{
    /// <summary>The experiment and arm.</summary>
    [JsonPropertyName("experiment")] public ExperimentArmReference? Experiment { get; init; }
    /// <summary>Fields the server sends that this SDK does not declare, kept so they reach you without an SDK release.</summary>
    [JsonIgnore] public IReadOnlyDictionary<string, JsonElement>? AdditionalProperties => ExtensionData?.AsReadOnly();
    [JsonExtensionData, JsonInclude] internal Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>An experiment key and one of its arm keys.</summary>
public sealed record ExperimentArmReference
{
    /// <summary>The experiment's key.</summary>
    [JsonPropertyName("key")] public string? Key { get; init; }
    /// <summary>The arm's key.</summary>
    [JsonPropertyName("arm")] public string? Arm { get; init; }
    /// <summary>Fields the server sends that this SDK does not declare, kept so they reach you without an SDK release.</summary>
    [JsonIgnore] public IReadOnlyDictionary<string, JsonElement>? AdditionalProperties => ExtensionData?.AsReadOnly();
    [JsonExtensionData, JsonInclude] internal Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>
/// An experiment's last evaluation. The server sends <c>{}</c> until the first one has run, so
/// <see cref="Window"/> and <see cref="Metrics"/> are null until then.
/// </summary>
public sealed record ExperimentResult
{
    /// <summary>The traffic it scored; null until evaluated.</summary>
    [JsonPropertyName("window")] public ExperimentWindow? Window { get; init; }
    /// <summary>Every metric, each a map of arm key to that arm's score; null until evaluated.</summary>
    [JsonPropertyName("metrics")] public ExperimentResultMetrics? Metrics { get; init; }
    /// <summary>Fields the server sends that this SDK does not declare, kept so they reach you without an SDK release.</summary>
    [JsonIgnore] public IReadOnlyDictionary<string, JsonElement>? AdditionalProperties => ExtensionData?.AsReadOnly();
    [JsonExtensionData, JsonInclude] internal Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>The traffic window an evaluation scored.</summary>
public sealed record ExperimentWindow
{
    /// <summary>ISO-8601 start; null if the server omits it or sends null.</summary>
    [JsonPropertyName("from")] public string? From { get; init; }
    /// <summary>ISO-8601 end; null if the server omits it or sends null.</summary>
    [JsonPropertyName("to")] public string? To { get; init; }
    /// <summary>Fields the server sends that this SDK does not declare, kept so they reach you without an SDK release.</summary>
    [JsonIgnore] public IReadOnlyDictionary<string, JsonElement>? AdditionalProperties => ExtensionData?.AsReadOnly();
    [JsonExtensionData, JsonInclude] internal Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>
/// Every metric of an evaluation, each a map of arm key to that arm's score. Rate metrics
/// (<see cref="CorrectnessPassRate"/>, <see cref="Feedback"/>, <see cref="Failures"/>) score with
/// <see cref="ExperimentRateScore"/>; average metrics (<see cref="CorrectnessScore"/>, <see cref="Cost"/>,
/// <see cref="Latency"/>) with <see cref="ExperimentAverageScore"/>. A metric the server omits or sends
/// as null reads as an empty map.
/// </summary>
public sealed record ExperimentResultMetrics
{
    private readonly IReadOnlyDictionary<string, ExperimentRateScore> _correctnessPassRate = NullFree.EmptyMap<ExperimentRateScore>();
    private readonly IReadOnlyDictionary<string, ExperimentRateScore> _feedback = NullFree.EmptyMap<ExperimentRateScore>();
    private readonly IReadOnlyDictionary<string, ExperimentRateScore> _failures = NullFree.EmptyMap<ExperimentRateScore>();
    private readonly IReadOnlyDictionary<string, ExperimentAverageScore> _correctnessScore = NullFree.EmptyMap<ExperimentAverageScore>();
    private readonly IReadOnlyDictionary<string, ExperimentAverageScore> _cost = NullFree.EmptyMap<ExperimentAverageScore>();
    private readonly IReadOnlyDictionary<string, ExperimentAverageScore> _latency = NullFree.EmptyMap<ExperimentAverageScore>();

    /// <summary>Correctness pass rate, higher is better.</summary>
    [JsonPropertyName("correctness_pass_rate")]
    public IReadOnlyDictionary<string, ExperimentRateScore> CorrectnessPassRate { get => _correctnessPassRate; init => _correctnessPassRate = NullFree.Map(value); }
    /// <summary>Like rate, higher is better.</summary>
    [JsonPropertyName("feedback")]
    public IReadOnlyDictionary<string, ExperimentRateScore> Feedback { get => _feedback; init => _feedback = NullFree.Map(value); }
    /// <summary>Failure rate, lower is better.</summary>
    [JsonPropertyName("failures")]
    public IReadOnlyDictionary<string, ExperimentRateScore> Failures { get => _failures; init => _failures = NullFree.Map(value); }
    /// <summary>Average correctness score, higher is better.</summary>
    [JsonPropertyName("correctness_score")]
    public IReadOnlyDictionary<string, ExperimentAverageScore> CorrectnessScore { get => _correctnessScore; init => _correctnessScore = NullFree.Map(value); }
    /// <summary>Average cost per request, lower is better.</summary>
    [JsonPropertyName("cost")]
    public IReadOnlyDictionary<string, ExperimentAverageScore> Cost { get => _cost; init => _cost = NullFree.Map(value); }
    /// <summary>Average latency (ms), lower is better.</summary>
    [JsonPropertyName("latency")]
    public IReadOnlyDictionary<string, ExperimentAverageScore> Latency { get => _latency; init => _latency = NullFree.Map(value); }
    /// <summary>Metrics the server adds later, by name, each still a map of arm key to score.</summary>
    [JsonIgnore] public IReadOnlyDictionary<string, JsonElement>? AdditionalProperties => ExtensionData?.AsReadOnly();
    [JsonExtensionData, JsonInclude] internal Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>One arm's score on one metric: the fields every metric shares.</summary>
public record ExperimentArmScore
{
    /// <summary>Requests (or votes, or evals) the arm was scored on. Required: a score without it fails binding.</summary>
    [JsonPropertyName("n"), JsonRequired] public long N { get; init; }
    /// <summary>The arm's rate or mean; null when <see cref="N"/> is 0.</summary>
    [JsonPropertyName("value")] public double? Value { get; init; }
    /// <summary><see cref="Value"/> minus the champion's; null for the champion.</summary>
    [JsonPropertyName("delta")] public double? Delta { get; init; }
    /// <summary>z-score against the champion; null for the champion or untested.</summary>
    [JsonPropertyName("z")] public double? Z { get; init; }
    /// <summary>The highest confidence level <see cref="Z"/> reaches (0.9, 0.95 or 0.99), or null.</summary>
    [JsonPropertyName("confidence")] public double? Confidence { get; init; }
    /// <summary>Simulated probability this arm is the best; null until every arm has data.</summary>
    [JsonPropertyName("p_winner")] public double? PWinner { get; init; }
    /// <summary>Why the difference wasn't tested (<c>needs_participants</c>, <c>needs_conversions</c>, <c>no_variance</c>), or null.</summary>
    [JsonPropertyName("note")] public string? Note { get; init; }
    /// <summary>Fields the server sends that this SDK does not declare, kept so they reach you without an SDK release.</summary>
    [JsonIgnore] public IReadOnlyDictionary<string, JsonElement>? AdditionalProperties => ExtensionData?.AsReadOnly();
    [JsonExtensionData, JsonInclude] internal Dictionary<string, JsonElement>? ExtensionData { get; set; }
}

/// <summary>A score on a rate metric (correctness pass rate, feedback, failures).</summary>
public sealed record ExperimentRateScore : ExperimentArmScore
{
    /// <summary>How many of <see cref="ExperimentArmScore.N"/> counted. Required: a score without it fails binding.</summary>
    [JsonPropertyName("conversions"), JsonRequired] public long Conversions { get; init; }
}

/// <summary>A score on an average metric (correctness score, cost, latency).</summary>
public sealed record ExperimentAverageScore : ExperimentArmScore
{
    /// <summary>The arm's mean.</summary>
    [JsonPropertyName("mean")] public double? Mean { get; init; }
    /// <summary>Sample standard deviation.</summary>
    [JsonPropertyName("stddev")] public double? Stddev { get; init; }
}

/// <summary>One challenger of a Squishling experiment, per fingerprint.</summary>
public sealed record ExperimentRevision
{
    /// <summary>The challenger's fingerprint.</summary>
    [JsonPropertyName("fingerprint")] public string? Fingerprint { get; init; }
    /// <summary><c>running</c>, <c>concluded</c> or <c>cancelled</c>.</summary>
    [JsonPropertyName("status")] public string? Status { get; init; }
    /// <summary>The challenger's latest share of traffic, if known.</summary>
    [JsonPropertyName("traffic_percent")] public double? TrafficPercent { get; init; }
    /// <summary>ISO-8601 time of the first registration; null until one arrives.</summary>
    [JsonPropertyName("registered_at")] public string? RegisteredAt { get; init; }
    /// <summary>ISO-8601 end time, if ended.</summary>
    [JsonPropertyName("ended_at")] public string? EndedAt { get; init; }
    /// <summary>Fields the server sends that this SDK does not declare, kept so they reach you without an SDK release.</summary>
    [JsonIgnore] public IReadOnlyDictionary<string, JsonElement>? AdditionalProperties => ExtensionData?.AsReadOnly();
    [JsonExtensionData, JsonInclude] internal Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
