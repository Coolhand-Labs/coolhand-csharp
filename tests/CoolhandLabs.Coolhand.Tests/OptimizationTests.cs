using System.Text.Json.Nodes;
using CoolhandLabs.Models;
using CoolhandLabs.Services;
using CoolhandLabs.Tests.Support;

namespace CoolhandLabs.Tests;

public class OptimizationTests
{
    private const string Base =
        "\"id\":\"opt1\",\"title\":\"Use a cheaper model\",\"status\":\"proposed\",\"optimization_type\":\"improvement\","
        + "\"category\":\"cost_reduction\",\"complexity\":\"low_complexity\",\"impact\":\"high_impact\",\"client_name\":\"Acme\","
        + "\"template_id\":\"tpl1\",\"template_name\":\"Summarize\",\"workload_name\":\"Support\",\"created_at\":\"2026-12-01T10:00:00Z\"";

    private static string Obj(string extra = "") => "{" + Base + (extra.Length == 0 ? "" : "," + extra) + "}";

    private static ServiceConfig Config(FakeHandler api) =>
        new() { ApiKey = "ch_key", BaseUrl = "https://coolhand.test", HttpMessageHandler = api };

    private static FakeHandler Responding(int status, string json, params (string, string)[] headers) =>
        new() { Responder = (_, _) => FakeHandler.Json(status, json, headers) };

    [Fact]
    public async Task ListReadsRequiredFieldsAndLeavesOptionalFieldsAbsent()
    {
        var api = Responding(200, "[" + Obj() + "]");
        var page = await new OptimizationService(Config(api)).ListOptimizationsAsync();
        var o = Assert.Single(page.Items);
        Assert.Equal("opt1", o.Id);
        Assert.Equal("Use a cheaper model", o.Title);
        Assert.Equal("proposed", o.Status);
        Assert.Equal("improvement", o.OptimizationType);
        Assert.Equal("cost_reduction", o.Category);
        Assert.Equal("low_complexity", o.Complexity);
        Assert.Equal("high_impact", o.Impact);
        Assert.Equal("Acme", o.ClientName);
        Assert.Equal("tpl1", o.TemplateId);
        Assert.Equal("Summarize", o.TemplateName);
        Assert.Equal("Support", o.WorkloadName);
        Assert.Equal("2026-12-01T10:00:00Z", o.CreatedAt);
        Assert.Null(o.OptimizationThesis);
        Assert.Null(o.DismissalExplanation);
        Assert.Null(o.ReasonCode);
        Assert.Null(o.DismissedBy);
        Assert.Null(o.DismissedAt);
        Assert.Null(o.ReopenExplanation);
        Assert.Null(o.ReopenedAt);
        Assert.Null(o.Warnings);
        Assert.Null(o.PrNumber);
        Assert.Null(o.PrUrl);
        Assert.Null(o.Assignment);
        Assert.Null(o.WorkItemUrl);
        Assert.Null(o.CompletionNote);
        Assert.Null(o.CompletedBy);
        Assert.Null(o.CompletionSource);
        Assert.Null(o.CompletedAt);
        foreach (var key in new[] { "completion_source", "completed_at", "dismissed_at", "warnings", "assignment" })
        {
            Assert.False(o.Raw!.ContainsKey(key), key);
        }
    }

    [Fact]
    public async Task AlwaysPresentNullableFieldsMayBeNull()
    {
        var json = "{\"id\":\"o\",\"title\":\"t\",\"status\":\"draft\",\"optimization_type\":\"setup\",\"category\":null,\"complexity\":null,"
                   + "\"impact\":null,\"client_name\":null,\"template_id\":null,\"template_name\":null,\"workload_name\":null,"
                   + "\"created_at\":\"2026-12-01T10:00:00Z\"}";
        var o = (await new OptimizationService(Config(Responding(200, "[" + json + "]"))).ListOptimizationsAsync()).Items[0];
        Assert.Null(o.Category);
        Assert.Null(o.Complexity);
        Assert.Null(o.Impact);
        Assert.Null(o.ClientName);
        Assert.Null(o.TemplateId);
        Assert.Null(o.TemplateName);
        Assert.Null(o.WorkloadName);
        Assert.True(o.Raw!.ContainsKey("category"));
    }

    [Fact]
    public async Task CompletedOptimizationCarriesCompletionSourceAndCompletedAt()
    {
        var extra = "\"status\":\"completed\",\"completion_source\":\"merged_change_suggestion\",\"completed_at\":\"2026-12-05T08:30:00Z\","
                    + "\"completed_by\":{\"name\":\"Ada\",\"type\":\"user\"},\"completion_note\":\"done\",\"work_item_url\":\"https://x.test/1\","
                    + "\"pr_number\":42,\"pr_url\":\"https://github.test/pr/42\"";
        var json = Obj(extra).Replace("\"status\":\"proposed\",", "");
        var o = (await new OptimizationService(Config(Responding(200, "[" + json + "]"))).ListOptimizationsAsync()).Items[0];
        Assert.Equal("completed", o.Status);
        Assert.Equal("merged_change_suggestion", o.CompletionSource);
        Assert.Equal("2026-12-05T08:30:00Z", o.CompletedAt);
        Assert.Equal(new OptimizationPerson("Ada", "user"), o.CompletedBy);
        Assert.Equal("done", o.CompletionNote);
        Assert.Equal("https://x.test/1", o.WorkItemUrl);
        Assert.Equal(42, o.PrNumber);
        Assert.Equal("https://github.test/pr/42", o.PrUrl);
        Assert.Null(o.DismissedAt);
    }

    [Fact]
    public async Task DismissedOptimizationCarriesDismissedAtAndReason()
    {
        var extra = "\"status\":\"dismissed\",\"dismissed_at\":\"2026-12-04T09:00:00Z\",\"reason_code\":\"not_now\","
                    + "\"dismissal_explanation\":\"later\",\"dismissed_by\":{\"name\":\"Coolhand\",\"type\":\"coolhand\"},"
                    + "\"reopen_explanation\":\"again\",\"reopened_at\":\"2026-12-06T09:00:00Z\",\"optimization_thesis\":\"thesis\"";
        var json = Obj(extra).Replace("\"status\":\"proposed\",", "");
        var o = (await new OptimizationService(Config(Responding(200, "[" + json + "]"))).ListOptimizationsAsync()).Items[0];
        Assert.Equal("dismissed", o.Status);
        Assert.Equal("2026-12-04T09:00:00Z", o.DismissedAt);
        Assert.Equal("not_now", o.ReasonCode);
        Assert.Equal("later", o.DismissalExplanation);
        Assert.Equal(new OptimizationPerson("Coolhand", "coolhand"), o.DismissedBy);
        Assert.Equal("again", o.ReopenExplanation);
        Assert.Equal("2026-12-06T09:00:00Z", o.ReopenedAt);
        Assert.Equal("thesis", o.OptimizationThesis);
        Assert.Null(o.CompletionSource);
        Assert.Null(o.CompletedAt);
    }

    [Fact]
    public async Task AssignmentAndWarningsAreTyped()
    {
        var extra = "\"assignment\":{\"assigned_to\":{\"name\":\"Bot\",\"type\":\"coolhand\"},\"assigned_at\":\"2026-11-20T00:00:00Z\","
                    + "\"days_ago\":17,\"stale\":true,\"work_item_url\":\"https://x.test/w\"},"
                    + "\"warnings\":[{\"kind\":\"cross_workload_link\",\"message\":\"m\",\"created_at\":\"2026-12-02T00:00:00Z\",\"reason\":\"r\","
                    + "\"feedback_ids\":[\"f1\",\"f2\"],\"feedback_workload_ids\":[\"w1\"]},"
                    + "{\"kind\":\"pr_closed_unmerged\",\"message\":\"closed\",\"created_at\":\"2026-12-03T00:00:00Z\",\"pr_url\":\"https://g.test/1\"},"
                    + "{\"kind\":\"brand_new_kind\",\"message\":\"x\",\"created_at\":\"2026-12-03T00:00:00Z\"}]";
        var o = (await new OptimizationService(Config(Responding(200, "[" + Obj(extra) + "]"))).ListOptimizationsAsync()).Items[0];
        var a = o.Assignment!;
        Assert.Equal(new OptimizationPerson("Bot", "coolhand"), a.AssignedTo);
        Assert.Equal("2026-11-20T00:00:00Z", a.AssignedAt);
        Assert.Equal(17, a.DaysAgo);
        Assert.True(a.Stale);
        Assert.Equal("https://x.test/w", a.WorkItemUrl);
        Assert.Equal(3, o.Warnings!.Count);
        var cross = o.Warnings[0];
        Assert.Equal("cross_workload_link", cross.Kind);
        Assert.Equal("r", cross.Reason);
        Assert.Equal(new[] { "f1", "f2" }, cross.FeedbackIds);
        Assert.Equal(new[] { "w1" }, cross.FeedbackWorkloadIds);
        Assert.Null(cross.PrUrl);
        Assert.Equal("https://g.test/1", o.Warnings[1].PrUrl);
        Assert.Null(o.Warnings[1].FeedbackIds);
        Assert.Equal("brand_new_kind", o.Warnings[2].Kind);
        Assert.Null(o.Warnings[2].Reason);
    }

    [Fact]
    public async Task ListParsesPaginationFromHeaders()
    {
        var api = Responding(200, "[" + Obj() + "]", ("X-Page", "2"), ("X-Per-Page", "10"), ("X-Total-Count", "31"), ("X-Total-Pages", "4"));
        var p = (await new OptimizationService(Config(api)).ListOptimizationsAsync(new ListOptimizationsParams { Page = 2, Per = 10 })).Pagination;
        Assert.Equal(new Pagination(2, 10, 31, 4, true, true), p);
    }

    [Fact]
    public async Task ListSendsFiltersAsQueryParamsInOrderAndPerNotPerPage()
    {
        var api = Responding(200, "[]");
        await new OptimizationService(Config(api)).ListOptimizationsAsync(new ListOptimizationsParams
        {
            Status = "proposed", OptimizationType = "improvement", Category = "cost_reduction", TemplateId = "t", WorkloadId = "w",
            OptimizationId = "o", Search = "cheap model", DaysBack = 30, SortBy = "created_at_desc", Page = 2, Per = 50,
        });
        var request = api.Requests.Single();
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("/api/v2/optimizations", request.Uri.AbsolutePath);
        Assert.Equal("?status=proposed&optimization_type=improvement&category=cost_reduction&template_id=t&workload_id=w&optimization_id=o"
                     + "&search=cheap+model&days_back=30&sort_by=created_at_desc&page=2&per=50", request.Uri.Query);
        Assert.DoesNotContain("per_page", request.Uri.Query);
        Assert.DoesNotContain("client_id", request.Uri.Query);
        Assert.Equal("ch_key", request.Header("x-api-key"));
    }

    [Fact]
    public async Task UnsetParamsAreNotSent()
    {
        var api = Responding(200, "[]");
        await new OptimizationService(Config(api)).ListOptimizationsAsync();
        Assert.Equal("", api.Requests.Single().Uri.Query);
    }

    [Fact]
    public async Task GetReturnsAgentInstructionsOnlyWhenPresent()
    {
        var api = Responding(200, Obj("\"agent_instructions\":\"# Do this\""));
        var service = new OptimizationService(Config(api));
        var detail = await service.GetOptimizationAsync("opt1");
        Assert.Equal("/api/v2/optimizations/opt1", api.Requests.Single().Uri.AbsolutePath);
        Assert.Equal("# Do this", detail.AgentInstructions);
        Assert.Equal("opt1", detail.Id);

        api.Responder = (_, _) => FakeHandler.Json(200, Obj());
        Assert.Null((await service.GetOptimizationAsync("opt1")).AgentInstructions);
    }

    [Fact]
    public async Task GetKeepsTheLifecycleFieldsWarningsAndRawOnTheDetail()
    {
        var extra = "\"status\":\"completed\",\"completion_source\":\"fixed_by_client\",\"completed_at\":\"2026-12-04T08:00:00Z\","
                    + "\"warnings\":[{\"kind\":\"pr_closed_unmerged\",\"message\":\"closed\",\"created_at\":\"2026-12-03T00:00:00Z\","
                    + "\"pr_url\":\"https://g.test/1\"}],\"agent_instructions\":\"# Do this\"";
        var json = Obj().Replace("\"status\":\"proposed\",", "");
        json = json.Substring(0, json.Length - 1) + "," + extra + "}";
        var detail = await new OptimizationService(Config(Responding(200, json))).GetOptimizationAsync("opt1");

        Assert.Equal("fixed_by_client", detail.CompletionSource);
        Assert.Equal("2026-12-04T08:00:00Z", detail.CompletedAt);
        Assert.Null(detail.DismissedAt);
        Assert.Equal("https://g.test/1", detail.Warnings!.Single().PrUrl);
        Assert.Equal("# Do this", detail.AgentInstructions);
        Assert.Equal("fixed_by_client", detail.Raw!["completion_source"]!.GetValue<string>());
        Assert.NotNull(detail.Raw!["agent_instructions"]);
    }

    [Fact]
    public async Task NonStringFeedbackIdsAreDroppedRatherThanBecomingEmptyStrings()
    {
        var extra = "\"warnings\":[{\"kind\":\"cross_workload_link\",\"message\":\"m\",\"created_at\":\"2026-12-02T00:00:00Z\","
                    + "\"feedback_ids\":[\"f1\",7,null]}]";
        var o = (await new OptimizationService(Config(Responding(200, "[" + Obj(extra) + "]"))).ListOptimizationsAsync()).Items[0];
        Assert.Equal(new[] { "f1" }, o.Warnings!.Single().FeedbackIds);
    }

    [Fact]
    public async Task ListItemsNeverCarryAgentInstructions()
    {
        var o = (await new OptimizationService(Config(Responding(200, "[" + Obj() + "]"))).ListOptimizationsAsync()).Items[0];
        Assert.IsNotType<OptimizationDetail>(o);
    }

    [Fact]
    public async Task GetPercentEncodesTheIdAsOneSegment()
    {
        var api = Responding(200, Obj());
        await new OptimizationService(Config(api)).GetOptimizationAsync("a/b c");
        Assert.Equal("/api/v2/optimizations/a%2Fb%20c", api.Requests.Single().Uri.AbsolutePath);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(null)]
    public void GetRejectsBlankAndDotSegmentIdsBeforeAnyRequest(string? id)
    {
        var api = new FakeHandler();
        Assert.Throws<ArgumentException>(() => { _ = new OptimizationService(Config(api)).GetOptimizationAsync(id!); });
        Assert.Empty(api.Requests);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(404)]
    [InlineData(422)]
    [InlineData(504)]
    public async Task ErrorsThrowWithTheHttpStatus(int status)
    {
        var service = new OptimizationService(Config(Responding(status, "{\"errors\":{\"base\":[\"nope\"]}}")));
        Assert.Equal(status, (await Assert.ThrowsAsync<CoolhandHttpException>(() => service.ListOptimizationsAsync())).StatusCode);
        Assert.Equal(status, (await Assert.ThrowsAsync<CoolhandHttpException>(() => service.GetOptimizationAsync("opt1"))).StatusCode);
    }

    [Fact]
    public async Task AnErrorNeverEchoesTheApiKey()
    {
        var service = new OptimizationService(Config(Responding(401, "{\"error\":\"bad key ch_key\"}")));
        var ex = await Assert.ThrowsAsync<CoolhandHttpException>(() => service.ListOptimizationsAsync());
        Assert.DoesNotContain("ch_key", ex.Message);
    }

    [Fact]
    public async Task AResponseMissingAnAlwaysPresentFieldThrows()
    {
        var service = new OptimizationService(Config(Responding(200, "[{\"id\":\"o\"}]")));
        await Assert.ThrowsAsync<CoolhandException>(() => service.ListOptimizationsAsync());
        var get = new OptimizationService(Config(Responding(200, "[]")));
        await Assert.ThrowsAsync<CoolhandException>(() => get.GetOptimizationAsync("o"));
    }

    [Fact]
    public async Task TheTopLevelClientExposesBothCalls()
    {
        await using var fake = new FakeCoolhand();
        fake.Api.Responder = (r, _) => r.RequestUri!.AbsolutePath.EndsWith("/optimizations", StringComparison.Ordinal)
            ? FakeHandler.Json(200, "[" + Obj() + "]")
            : FakeHandler.Json(200, Obj("\"agent_instructions\":\"brief\""));
        var page = await fake.Client.ListOptimizationsAsync(new ListOptimizationsParams { Status = "proposed" });
        Assert.Equal("opt1", page.Items[0].Id);
        Assert.Equal("brief", (await fake.Client.GetOptimizationAsync("opt1")).AgentInstructions);
    }
}
