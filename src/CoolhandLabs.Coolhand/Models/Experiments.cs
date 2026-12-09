using System.Text.Json;
using System.Text.Json.Serialization;

namespace CoolhandLabs.Models;

// Enum-valued fields are plain strings so a value the server adds later (a new kind, metric or
// verdict) never fails deserialization; the values the API defines today are listed in each doc.

/// <summary>An A/B test as <c>GET /api/v2/experiments</c> lists it (no <c>result</c>; see <see cref="ExperimentDetail"/>).</summary>
public record ExperimentSummary
{
    /// <summary>Experiment hashid.</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    /// <summary>Your key for the experiment, unique within the client.</summary>
    [JsonPropertyName("key")] public string Key { get; init; } = "";
    /// <summary>Display name.</summary>
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    /// <summary>The hypothesis, if one was given.</summary>
    [JsonPropertyName("hypothesis")] public string? Hypothesis { get; init; }
    /// <summary><c>model</c>, <c>temperature</c>, <c>provider</c>, <c>mixed</c>, <c>prompt</c>, <c>bakeoff</c> or <c>custom</c>.</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = "";
    /// <summary><c>detected</c>, <c>bakeoff</c>, <c>api</c>, <c>admin</c> or <c>squishling</c>.</summary>
    [JsonPropertyName("origin")] public string Origin { get; init; } = "";
    /// <summary><c>running</c>, <c>concluded</c> or <c>cancelled</c>.</summary>
    [JsonPropertyName("status")] public string Status { get; init; } = "";
    /// <summary>One of the six metric names in <see cref="ExperimentResultMetrics"/>.</summary>
    [JsonPropertyName("primary_metric")] public string PrimaryMetric { get; init; } = "";
    /// <summary>Workload hashid, if any.</summary>
    [JsonPropertyName("workload_id")] public string? WorkloadId { get; init; }
    /// <summary>ISO-8601 start time.</summary>
    [JsonPropertyName("started_at")] public string StartedAt { get; init; } = "";
    /// <summary>ISO-8601 time the experiment is due to be evaluated.</summary>
    [JsonPropertyName("evaluate_at")] public string EvaluateAt { get; init; } = "";
    /// <summary>ISO-8601 end time; null while running.</summary>
    [JsonPropertyName("ended_at")] public string? EndedAt { get; init; }
    /// <summary>ISO-8601 time of the last evaluation; null until the first.</summary>
    [JsonPropertyName("evaluated_at")] public string? EvaluatedAt { get; init; }
    /// <summary><c>winner</c>, <c>equivalent</c>, <c>inconclusive</c>, or null.</summary>
    [JsonPropertyName("verdict")] public string? Verdict { get; init; }
    /// <summary>The arm the last evaluation recommends, if any.</summary>
    [JsonPropertyName("recommended_arm_key")] public string? RecommendedArmKey { get; init; }
    /// <summary>The champion and challenger arms.</summary>
    [JsonPropertyName("arms")] public IReadOnlyList<ExperimentArm> Arms { get; init; } = Array.Empty<ExperimentArm>();
    /// <summary>Fields the server sends that this SDK does not declare, kept so they reach you without an SDK release.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalProperties { get; init; }
}

/// <summary>One experiment from <c>GET /api/v2/experiments/{id}</c>, with its last evaluation.</summary>
public sealed record ExperimentDetail : ExperimentSummary
{
    /// <summary>The last evaluation; <see cref="ExperimentResult.Metrics"/> is null until the first has run.</summary>
    [JsonPropertyName("result")] public ExperimentResult Result { get; init; } = new();
    /// <summary>A Squishling experiment's challengers, one per fingerprint, oldest first; empty for other experiments.</summary>
    [JsonPropertyName("revisions")] public IReadOnlyList<ExperimentRevision> Revisions { get; init; } = Array.Empty<ExperimentRevision>();
}

/// <summary>One arm of an experiment.</summary>
public sealed record ExperimentArm
{
    /// <summary>The arm's key, unique within the experiment.</summary>
    [JsonPropertyName("key")] public string Key { get; init; } = "";
    /// <summary>Display name.</summary>
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    /// <summary><c>champion</c> or <c>challenger</c>.</summary>
    [JsonPropertyName("role")] public string Role { get; init; } = "";
    /// <summary><c>template</c>, <c>metadata_tag</c>, <c>bakeoff_champion</c> or <c>bakeoff_challenger</c>.</summary>
    [JsonPropertyName("arm_type")] public string ArmType { get; init; } = "";
    /// <summary>Hashid of the template whose traffic is this arm, if any.</summary>
    [JsonPropertyName("template_id")] public string? TemplateId { get; init; }
    /// <summary>For an arm scored on tagged logs: send this as <c>declared</c> on each of its logs; otherwise null.</summary>
    [JsonPropertyName("declared")] public ExperimentArmDeclaration? Declared { get; init; }
}

/// <summary>The <c>declared</c> value that tags a log as traffic for one arm.</summary>
public sealed record ExperimentArmDeclaration
{
    /// <summary>The experiment and arm.</summary>
    [JsonPropertyName("experiment")] public ExperimentArmReference? Experiment { get; init; }
}

/// <summary>An experiment key and one of its arm keys.</summary>
public sealed record ExperimentArmReference
{
    /// <summary>The experiment's key.</summary>
    [JsonPropertyName("key")] public string? Key { get; init; }
    /// <summary>The arm's key.</summary>
    [JsonPropertyName("arm")] public string? Arm { get; init; }
}

/// <summary>
/// An experiment's last evaluation. The server sends <c>{}</c> until the first one has run, so
/// <see cref="Window"/> and <see cref="Metrics"/> are null until then.
/// </summary>
public sealed record ExperimentResult
{
    /// <summary>The traffic it scored; null until evaluated.</summary>
    [JsonPropertyName("window")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExperimentWindow? Window { get; init; }

    /// <summary>Every metric, each a map of arm key to that arm's score; null until evaluated.</summary>
    [JsonPropertyName("metrics")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExperimentResultMetrics? Metrics { get; init; }

    /// <summary>Fields the server sends that this SDK does not declare, kept so they reach you without an SDK release.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalProperties { get; init; }
}

/// <summary>The traffic window an evaluation scored.</summary>
public sealed record ExperimentWindow
{
    /// <summary>ISO-8601 start.</summary>
    [JsonPropertyName("from")] public string From { get; init; } = "";
    /// <summary>ISO-8601 end.</summary>
    [JsonPropertyName("to")] public string To { get; init; } = "";
}

/// <summary>
/// Every metric of an evaluation, each a map of arm key to that arm's score. Rate metrics
/// (<see cref="CorrectnessPassRate"/>, <see cref="Feedback"/>, <see cref="Failures"/>) score with
/// <see cref="ExperimentRateScore"/>; average metrics (<see cref="CorrectnessScore"/>, <see cref="Cost"/>,
/// <see cref="Latency"/>) with <see cref="ExperimentAverageScore"/>.
/// </summary>
public sealed record ExperimentResultMetrics
{
    /// <summary>Correctness pass rate, higher is better.</summary>
    [JsonPropertyName("correctness_pass_rate")]
    public IReadOnlyDictionary<string, ExperimentRateScore> CorrectnessPassRate { get; init; } = new Dictionary<string, ExperimentRateScore>();
    /// <summary>Like rate, higher is better.</summary>
    [JsonPropertyName("feedback")]
    public IReadOnlyDictionary<string, ExperimentRateScore> Feedback { get; init; } = new Dictionary<string, ExperimentRateScore>();
    /// <summary>Failure rate, lower is better.</summary>
    [JsonPropertyName("failures")]
    public IReadOnlyDictionary<string, ExperimentRateScore> Failures { get; init; } = new Dictionary<string, ExperimentRateScore>();
    /// <summary>Average correctness score, higher is better.</summary>
    [JsonPropertyName("correctness_score")]
    public IReadOnlyDictionary<string, ExperimentAverageScore> CorrectnessScore { get; init; } = new Dictionary<string, ExperimentAverageScore>();
    /// <summary>Average cost per request, lower is better.</summary>
    [JsonPropertyName("cost")]
    public IReadOnlyDictionary<string, ExperimentAverageScore> Cost { get; init; } = new Dictionary<string, ExperimentAverageScore>();
    /// <summary>Average latency (ms), lower is better.</summary>
    [JsonPropertyName("latency")]
    public IReadOnlyDictionary<string, ExperimentAverageScore> Latency { get; init; } = new Dictionary<string, ExperimentAverageScore>();
    /// <summary>Metrics the server adds later, by name, each still a map of arm key to score.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalProperties { get; init; }
}

/// <summary>One arm's score on one metric: the fields every metric shares.</summary>
public record ExperimentArmScore
{
    /// <summary>Requests (or votes, or evals) the arm was scored on.</summary>
    [JsonPropertyName("n")] public long N { get; init; }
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
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalProperties { get; init; }
}

/// <summary>A score on a rate metric (correctness pass rate, feedback, failures).</summary>
public sealed record ExperimentRateScore : ExperimentArmScore
{
    /// <summary>How many of <see cref="ExperimentArmScore.N"/> counted.</summary>
    [JsonPropertyName("conversions")] public long Conversions { get; init; }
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
    [JsonPropertyName("fingerprint")] public string Fingerprint { get; init; } = "";
    /// <summary><c>running</c>, <c>concluded</c> or <c>cancelled</c>.</summary>
    [JsonPropertyName("status")] public string Status { get; init; } = "";
    /// <summary>The challenger's latest share of traffic, if known.</summary>
    [JsonPropertyName("traffic_percent")] public double? TrafficPercent { get; init; }
    /// <summary>ISO-8601 time of the first registration; null until one arrives.</summary>
    [JsonPropertyName("registered_at")] public string? RegisteredAt { get; init; }
    /// <summary>ISO-8601 end time, if ended.</summary>
    [JsonPropertyName("ended_at")] public string? EndedAt { get; init; }
}
