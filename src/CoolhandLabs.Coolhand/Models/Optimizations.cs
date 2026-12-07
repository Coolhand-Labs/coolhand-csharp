using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using CoolhandLabs.Internal;

namespace CoolhandLabs.Models;

/// <summary>Filters for <c>ListOptimizationsAsync</c>. There is no client id: the client comes from the API key.</summary>
public sealed record ListOptimizationsParams
{
    /// <summary><c>draft</c>, <c>proposed</c>, <c>dismissed</c>, <c>completed</c> or <c>queued</c>.</summary>
    public string? Status { get; init; }
    /// <summary><c>improvement</c>, <c>suggestion</c>, <c>setup</c>, <c>error_fix</c>, <c>operational</c> or <c>wildcard_report</c>.</summary>
    public string? OptimizationType { get; init; }
    /// <summary>For example <c>cost_reduction</c>, <c>quality_improvement</c> or <c>model_deprecation</c>.</summary>
    public string? Category { get; init; }
    /// <summary>Only optimizations on this template (hashid).</summary>
    public string? TemplateId { get; init; }
    /// <summary>Only optimizations on templates in this workload (hashid).</summary>
    public string? WorkloadId { get; init; }
    /// <summary>Only this optimization (hashid).</summary>
    public string? OptimizationId { get; init; }
    /// <summary>Case-insensitive substring of the title, analysis or plan.</summary>
    public string? Search { get; init; }
    /// <summary>Created (or reopened) within this many days.</summary>
    public int? DaysBack { get; init; }
    /// <summary><c>impact_desc</c> (the default), <c>complexity_asc</c> or <c>created_at_desc</c>.</summary>
    public string? SortBy { get; init; }
    /// <summary>Page number (1-based).</summary>
    public int? Page { get; init; }
    /// <summary>Page size (server default 25, max 100).</summary>
    public int? Per { get; init; }
}

/// <summary>A person or agent named on an optimization.</summary>
/// <param name="Name">Display name.</param>
/// <param name="Type"><c>user</c> or <c>coolhand</c>.</param>
public sealed record OptimizationPerson(string? Name, string? Type)
{
    /// <summary>Reads a person from its JSON.</summary>
    public static OptimizationPerson FromJson(JsonNode node) => new(Json.Text(node, "name"), Json.Text(node, "type"));
}

/// <summary>Who says they are working on a proposed optimization. Only a hint: check <see cref="Stale"/> before relying on it.</summary>
/// <param name="AssignedTo">The assignee.</param>
/// <param name="AssignedAt">When it was assigned (ISO 8601).</param>
/// <param name="DaysAgo">Days since assignment.</param>
/// <param name="Stale">True once it has gone unresolved for 7 days or more.</param>
/// <param name="WorkItemUrl">The work item, when one was given; null when absent.</param>
public sealed record OptimizationAssignment(OptimizationPerson? AssignedTo, string? AssignedAt, long? DaysAgo, bool? Stale, string? WorkItemUrl)
{
    /// <summary>Reads an assignment from its JSON.</summary>
    public static OptimizationAssignment FromJson(JsonNode node) => new(
        node is JsonObject o && o["assigned_to"] is JsonObject person ? OptimizationPerson.FromJson(person) : null,
        Json.Text(node, "assigned_at"), OptimizationJson.Long(node, "days_ago"), OptimizationJson.Bool(node, "stale"),
        Json.Text(node, "work_item_url"));
}

/// <summary>Something on an optimization that needs a reviewer's attention. The kind is open: the server may add more.</summary>
/// <param name="Kind">For example <c>cross_workload_link</c> or <c>pr_closed_unmerged</c>.</param>
/// <param name="Message">Human-readable message.</param>
/// <param name="CreatedAt">When it was raised (ISO 8601).</param>
/// <param name="Reason">Why, for kinds that carry one; null when absent.</param>
/// <param name="FeedbackIds">Feedback hashids (<c>cross_workload_link</c>); null when absent.</param>
/// <param name="FeedbackWorkloadIds">Their workload hashids (<c>cross_workload_link</c>); null when absent.</param>
/// <param name="PrUrl">The pull request (<c>pr_closed_unmerged</c>); null when absent.</param>
public sealed record OptimizationWarning(
    string Kind,
    string Message,
    string CreatedAt,
    string? Reason,
    IReadOnlyList<string>? FeedbackIds,
    IReadOnlyList<string>? FeedbackWorkloadIds,
    string? PrUrl)
{
    /// <summary>Reads a warning from its JSON.</summary>
    public static OptimizationWarning FromJson(JsonNode node) => new(
        OptimizationJson.Required(node, "kind"), OptimizationJson.Required(node, "message"), OptimizationJson.Required(node, "created_at"),
        Json.Text(node, "reason"), OptimizationJson.Strings(node, "feedback_ids"), OptimizationJson.Strings(node, "feedback_workload_ids"),
        Json.Text(node, "pr_url"));
}

/// <summary>
/// One of Coolhand's recommendations for cheaper, faster or better prompts and workflows. Optional fields
/// are omitted from the response, never <c>null</c>, when they do not apply: they are null here, and
/// <see cref="Raw"/> tells absent from present.
/// </summary>
public record Optimization
{
    /// <summary>Hashid.</summary>
    public required string Id { get; init; }
    /// <summary>Title.</summary>
    public required string Title { get; init; }
    /// <summary><c>draft</c>, <c>proposed</c>, <c>dismissed</c>, <c>completed</c> or <c>queued</c>.</summary>
    public required string Status { get; init; }
    /// <summary><c>improvement</c>, <c>suggestion</c>, <c>setup</c>, <c>error_fix</c>, <c>operational</c> or <c>wildcard_report</c>.</summary>
    public required string OptimizationType { get; init; }
    /// <summary>Category, such as <c>cost_reduction</c>; null when the server sent null.</summary>
    public required string? Category { get; init; }
    /// <summary><c>low_complexity</c>, <c>medium_complexity</c> or <c>high_complexity</c>; null when the server sent null.</summary>
    public required string? Complexity { get; init; }
    /// <summary><c>low_impact</c>, <c>medium_impact</c> or <c>high_impact</c>; null when the server sent null.</summary>
    public required string? Impact { get; init; }
    /// <summary>Client name; null when the server sent null.</summary>
    public required string? ClientName { get; init; }
    /// <summary>Template hashid; null when the server sent null.</summary>
    public required string? TemplateId { get; init; }
    /// <summary>Template name; null when the server sent null.</summary>
    public required string? TemplateName { get; init; }
    /// <summary>Workload name; null when the server sent null.</summary>
    public required string? WorkloadName { get; init; }
    /// <summary>Creation time (ISO 8601 UTC).</summary>
    public required string CreatedAt { get; init; }

    /// <summary>The optimization's thesis.</summary>
    public string? OptimizationThesis { get; init; }
    /// <summary>The explanation given when it was dismissed.</summary>
    public string? DismissalExplanation { get; init; }
    /// <summary>Why it was dismissed: <c>not_relevant</c>, <c>already_done</c>, <c>wrong_analysis</c>, <c>insufficient_context</c>, <c>too_risky</c>, <c>not_now</c> or <c>other</c>.</summary>
    public string? ReasonCode { get; init; }
    /// <summary>Who dismissed it, when known.</summary>
    public OptimizationPerson? DismissedBy { get; init; }
    /// <summary>When it was dismissed (ISO 8601 UTC); only while <see cref="Status"/> is <c>dismissed</c>.</summary>
    public string? DismissedAt { get; init; }
    /// <summary>The explanation given when it was reopened.</summary>
    public string? ReopenExplanation { get; init; }
    /// <summary>When it was reopened (ISO 8601 UTC).</summary>
    public string? ReopenedAt { get; init; }
    /// <summary>Things that need a reviewer's attention.</summary>
    public IReadOnlyList<OptimizationWarning>? Warnings { get; init; }
    /// <summary>Linked pull or merge request number.</summary>
    public long? PrNumber { get; init; }
    /// <summary>Linked pull or merge request URL.</summary>
    public string? PrUrl { get; init; }
    /// <summary>Who says they are working on it, while it is <c>proposed</c>.</summary>
    public OptimizationAssignment? Assignment { get; init; }
    /// <summary>The work item; only while <see cref="Status"/> is <c>completed</c>.</summary>
    public string? WorkItemUrl { get; init; }
    /// <summary>The completion note.</summary>
    public string? CompletionNote { get; init; }
    /// <summary>Who completed it, when known.</summary>
    public OptimizationPerson? CompletedBy { get; init; }
    /// <summary>
    /// How it was completed, only while <see cref="Status"/> is <c>completed</c>: <c>detected</c> (seen in LLM traffic),
    /// <c>fixed_by_client</c> (an agent or person reported it, or the fix was found already merged), <c>merged_change_suggestion</c>
    /// (a Coolhand change suggestion was merged) or <c>manual</c>.
    /// </summary>
    public string? CompletionSource { get; init; }
    /// <summary>When it was completed (ISO 8601 UTC); only while <see cref="Status"/> is <c>completed</c>.</summary>
    public string? CompletedAt { get; init; }

    /// <summary>The full JSON object, for telling an omitted field from a null one.</summary>
    public JsonObject? Raw { get; init; }

    /// <summary>Reads an optimization from its JSON.</summary>
    /// <exception cref="CoolhandException">If <paramref name="node"/> is not an object or lacks an always-present field.</exception>
    public static Optimization FromJson(JsonNode node)
    {
        var o = OptimizationJson.Object(node);
        return new Optimization
        {
            Id = OptimizationJson.Required(o, "id"),
            Title = OptimizationJson.Required(o, "title"),
            Status = OptimizationJson.Required(o, "status"),
            OptimizationType = OptimizationJson.Required(o, "optimization_type"),
            Category = Json.Text(o, "category"),
            Complexity = Json.Text(o, "complexity"),
            Impact = Json.Text(o, "impact"),
            ClientName = Json.Text(o, "client_name"),
            TemplateId = Json.Text(o, "template_id"),
            TemplateName = Json.Text(o, "template_name"),
            WorkloadName = Json.Text(o, "workload_name"),
            CreatedAt = OptimizationJson.Required(o, "created_at"),
            OptimizationThesis = Json.Text(o, "optimization_thesis"),
            DismissalExplanation = Json.Text(o, "dismissal_explanation"),
            ReasonCode = Json.Text(o, "reason_code"),
            DismissedBy = OptimizationJson.Person(o, "dismissed_by"),
            DismissedAt = Json.Text(o, "dismissed_at"),
            ReopenExplanation = Json.Text(o, "reopen_explanation"),
            ReopenedAt = Json.Text(o, "reopened_at"),
            Warnings = o["warnings"] is JsonArray warnings
                ? warnings.OfType<JsonObject>().Select(OptimizationWarning.FromJson).ToList()
                : null,
            PrNumber = OptimizationJson.Long(o, "pr_number"),
            PrUrl = Json.Text(o, "pr_url"),
            Assignment = o["assignment"] is JsonObject assignment ? OptimizationAssignment.FromJson(assignment) : null,
            WorkItemUrl = Json.Text(o, "work_item_url"),
            CompletionNote = Json.Text(o, "completion_note"),
            CompletedBy = OptimizationJson.Person(o, "completed_by"),
            CompletionSource = Json.Text(o, "completion_source"),
            CompletedAt = Json.Text(o, "completed_at"),
            Raw = (JsonObject)o.DeepClone(),
        };
    }
}

/// <summary>An optimization as <c>GetOptimizationAsync</c> returns it: the list shape plus the agent brief.</summary>
public sealed record OptimizationDetail : Optimization
{
    /// <summary>A markdown brief for an agent; only while <see cref="Optimization.Status"/> is <c>proposed</c>.</summary>
    public string? AgentInstructions { get; init; }

    /// <summary>Reads an optimization with its agent brief from its JSON.</summary>
    /// <exception cref="CoolhandException">If <paramref name="node"/> is not an object or lacks an always-present field.</exception>
    public static new OptimizationDetail FromJson(JsonNode node)
    {
        var b = Optimization.FromJson(node);
        return new OptimizationDetail(b) { AgentInstructions = Json.Text(node, "agent_instructions") };
    }

    /// <summary>Creates an empty detail; set the required properties with an object initializer.</summary>
    public OptimizationDetail()
    {
    }

    [SetsRequiredMembers]
    private OptimizationDetail(Optimization original) : base(original)
    {
    }
}

internal static class OptimizationJson
{
    public static JsonObject Object(JsonNode node) =>
        node as JsonObject ?? throw new CoolhandException("Optimization response was not a JSON object");

    public static string Required(JsonNode node, string key) =>
        Json.Text(node, key) ?? throw new CoolhandException("Optimization response is missing \"" + key + "\"");

    public static long? Long(JsonNode node, string key) =>
        node is JsonObject o && o[key] is JsonValue v && v.TryGetValue<long>(out var n) ? n : null;

    public static bool? Bool(JsonNode node, string key) =>
        node is JsonObject o && o[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    public static OptimizationPerson? Person(JsonObject o, string key) =>
        o[key] is JsonObject person ? OptimizationPerson.FromJson(person) : null;

    public static IReadOnlyList<string>? Strings(JsonNode node, string key) =>
        node is JsonObject o && o[key] is JsonArray array
            ? array.Select(item => Json.AsString(item) ?? "").ToList()
            : null;
}
