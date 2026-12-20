using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using CoolhandLabs.Internal;

namespace CoolhandLabs.Models;

/// <summary>How one apprentice call turned out, judged from what people did with the Ruby answer.</summary>
public enum ApprenticeComparisonCategory
{
    /// <summary><c>both_right</c></summary>
    BothRight,
    /// <summary><c>apprentice_right</c></summary>
    ApprenticeRight,
    /// <summary><c>champion_right</c></summary>
    ChampionRight,
    /// <summary><c>both_wrong</c></summary>
    BothWrong,
    /// <summary><c>weak_negative</c></summary>
    WeakNegative,
    /// <summary><c>unresolved_disagreement</c></summary>
    UnresolvedDisagreement,
    /// <summary><c>agreement_unlabelled</c></summary>
    AgreementUnlabelled,
}

/// <summary>The sign test's verdict; <see cref="InsufficientData"/> until <c>Decisive</c> reaches <c>MinDecisive</c>.</summary>
public enum ApprenticeComparisonVerdict
{
    /// <summary><c>insufficient_data</c></summary>
    InsufficientData,
    /// <summary><c>no_difference</c></summary>
    NoDifference,
    /// <summary><c>apprentice_better</c></summary>
    ApprenticeBetter,
    /// <summary><c>champion_better</c></summary>
    ChampionBetter,
}

/// <summary>What showed which answer was right on a call.</summary>
public enum ApprenticeComparisonEvidence
{
    /// <summary><c>structured</c></summary>
    Structured,
    /// <summary><c>legacy</c></summary>
    Legacy,
}

/// <summary>
/// One end of a <c>since</c>/<c>until</c> window: a <see cref="DateTimeOffset"/> (sent as ISO-8601 UTC)
/// or an ISO-8601 string passed through for the server to validate.
/// </summary>
public readonly record struct TimeBound
{
    private readonly string? _wire;

    /// <summary>A bound from an ISO-8601 string.</summary>
    /// <exception cref="ArgumentException">If <paramref name="iso8601"/> is null or blank.</exception>
    public TimeBound(string iso8601)
    {
        if (JsText.IsBlank(iso8601)) throw new ArgumentException("A time bound must be a non-blank ISO-8601 string", nameof(iso8601));
        _wire = iso8601;
    }

    /// <summary>A bound from an instant.</summary>
    public TimeBound(DateTimeOffset instant) => _wire = JsText.IsoTimestamp(instant);

    /// <summary>The text sent on the wire.</summary>
    internal string? Wire => _wire;

    /// <summary>An instant as a bound.</summary>
    public static implicit operator TimeBound(DateTimeOffset instant) => new(instant);

    /// <summary>An ISO-8601 string as a bound.</summary>
    public static implicit operator TimeBound(string iso8601) => new(iso8601);
}

/// <summary>Filters for <c>GetApprenticeComparisonAsync</c>. An unknown <see cref="WorkloadId"/> or a bad window is a 422 from the server.</summary>
public sealed record ApprenticeComparisonParams
{
    /// <summary>Workload hashid.</summary>
    public string? WorkloadId { get; init; }

    /// <summary>Start of the window. Default: 30 days before <see cref="Until"/>.</summary>
    public TimeBound? Since { get; init; }

    /// <summary>End of the window. Default: now. Must be after <see cref="Since"/>, at most 180 days later.</summary>
    public TimeBound? Until { get; init; }

    /// <summary>Only list <c>Examples</c> with this outcome; the summary is unaffected.</summary>
    public ApprenticeComparisonCategory? Category { get; init; }

    /// <summary>The answer field that is compared. Default: the first field ending in <c>_id</c>.</summary>
    public string? AnswerKey { get; init; }

    /// <summary>Page of examples.</summary>
    public int? Page { get; init; }

    /// <summary>Examples per page; at most 100 (default 25). Sent as <c>per</c>.</summary>
    public int? Per { get; init; }
}

/// <summary>The span a comparison covers.</summary>
public sealed record ApprenticeComparisonWindow
{
    /// <summary>Start of the window.</summary>
    public required DateTimeOffset From { get; init; }

    /// <summary>End of the window.</summary>
    public required DateTimeOffset To { get; init; }
}

/// <summary>The paired exact sign test over calls where the two answers differed and a person's action showed who was right.</summary>
public sealed record ApprenticeComparisonResult
{
    /// <summary>Calls the apprentice got right where the champion did not.</summary>
    public required int ApprenticeRight { get; init; }

    /// <summary>Calls the champion got right where the apprentice did not.</summary>
    public required int ChampionRight { get; init; }

    /// <summary>Wording-based evidence that the apprentice was right; reported but not part of the test.</summary>
    public required int LegacyApprenticeRight { get; init; }

    /// <summary><c>ApprenticeRight + ChampionRight</c>.</summary>
    public required int Decisive { get; init; }

    /// <summary>The decisive calls needed before the verdict is anything but <see cref="ApprenticeComparisonVerdict.InsufficientData"/>.</summary>
    public required int MinDecisive { get; init; }

    /// <summary>The sign test's p-value.</summary>
    public required double PValue { get; init; }

    /// <summary>The server's verdict; never computed by the SDK.</summary>
    public required ApprenticeComparisonVerdict Verdict { get; init; }
}

/// <summary>How the apprentice compares with its champion over the window.</summary>
public sealed record ApprenticeComparisonSummary
{
    /// <summary>The answer field compared, or null when no call carried one.</summary>
    public string? AnswerKey { get; init; }

    /// <summary>The span covered.</summary>
    public required ApprenticeComparisonWindow Window { get; init; }

    /// <summary>Calls in the window.</summary>
    public required int Calls { get; init; }

    /// <summary>Calls whose answer lacks <see cref="AnswerKey"/>, so can't be compared.</summary>
    public required int CallsWithoutAnswerKey { get; init; }

    /// <summary>The share of calls where both answered the same, or null with no comparable calls.</summary>
    public double? AgreementRate { get; init; }

    /// <summary>Calls where the two answers differed.</summary>
    public required int Disagreements { get; init; }

    /// <summary>The share of disagreements a person's action settled.</summary>
    public double? LabelCoverage { get; init; }

    /// <summary>The server's call cap was hit, so the summary covers only the newest calls in the window.</summary>
    public required bool Truncated { get; init; }

    /// <summary>Calls per category, keyed by the category's wire name (e.g. <c>both_right</c>).</summary>
    public required IReadOnlyDictionary<string, int> Counts { get; init; }

    /// <summary>The sign test.</summary>
    public required ApprenticeComparisonResult Comparison { get; init; }

    /// <summary>Open-ended breakdown by the champion's answer (the API definition does not fix its shape).</summary>
    public required JsonObject ByChampionAnswer { get; init; }

    /// <summary>Open-ended breakdown by the apprentice's confidence (the API definition does not fix its shape).</summary>
    public required JsonObject ByApprenticeConfidence { get; init; }
}

/// <summary>One apprentice call.</summary>
public sealed record ApprenticeComparisonExample
{
    /// <summary>Request log hashid.</summary>
    public required string LogId { get; init; }

    /// <summary>The call's id.</summary>
    public required string CallId { get; init; }

    /// <summary>When the call was made.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>How the call turned out.</summary>
    public required ApprenticeComparisonCategory Category { get; init; }

    /// <summary>Whether the two answers matched.</summary>
    public required bool Agree { get; init; }

    /// <summary>The apprentice's answer.</summary>
    public string? ApprenticeAnswer { get; init; }

    /// <summary>The Ruby implementation's answer.</summary>
    public string? ChampionAnswer { get; init; }

    /// <summary>The apprentice's confidence.</summary>
    public double? ApprenticeConfidence { get; init; }

    /// <summary>The answer a person chose, when their action showed one.</summary>
    public string? HumanAnswer { get; init; }

    /// <summary>What showed who was right, or null when nothing did.</summary>
    public ApprenticeComparisonEvidence? Evidence { get; init; }

    /// <summary>Feedback hashid.</summary>
    public string? HumanFeedbackId { get; init; }
}

/// <summary>A comparison of a Squishling apprentice with its champion: the summary plus one page of calls.</summary>
public sealed record ApprenticeComparisonResponse
{
    /// <summary>The comparison over every call in the window (the newest when <see cref="ApprenticeComparisonSummary.Truncated"/>); not paginated.</summary>
    public required ApprenticeComparisonSummary Summary { get; init; }

    /// <summary>One page of calls, filtered by <see cref="ApprenticeComparisonParams.Category"/>.</summary>
    public required IReadOnlyList<ApprenticeComparisonExample> Examples { get; init; }

    /// <summary>Read from the <c>X-Page</c>, <c>X-Per-Page</c>, <c>X-Total-Count</c> and <c>X-Total-Pages</c> headers, which count <see cref="Examples"/>.</summary>
    public required Pagination Pagination { get; init; }
}

/// <summary>Snake-case wire names for the apprentice comparison's enums and properties.</summary>
internal static class ApprenticeComparisonWire
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) },
    };

    /// <summary>The wire name of <paramref name="category"/>, e.g. <c>both_right</c>.</summary>
    internal static string Name(ApprenticeComparisonCategory category)
    {
        if (!Enum.IsDefined(category)) throw new ArgumentException("Unknown apprentice comparison category: " + (int)category);
        return JsonNamingPolicy.SnakeCaseLower.ConvertName(category.ToString());
    }
}
