using System.Text.Json.Nodes;
using CoolhandLabs.Models;
using CoolhandLabs.Services;
using CoolhandLabs.Tests.Support;

namespace CoolhandLabs.Tests;

public class ApprenticeComparisonTests
{
    private const string Key = "private-key-123";

    private static ServiceConfig Config(FakeHandler api, bool dryRun = false) =>
        new() { ApiKey = Key, BaseUrl = "https://coolhand.test", HttpMessageHandler = api, DryRun = dryRun };

    private const string SummaryJson = """
        {
          "answer_key": "ledger_item_id",
          "window": { "from": "2026-11-09T00:00:00Z", "to": "2026-12-09T00:00:00.123+02:00" },
          "calls": 12,
          "calls_without_answer_key": 1,
          "agreement_rate": 0.75,
          "disagreements": 3,
          "label_coverage": 0.6667,
          "truncated": true,
          "counts": { "both_right": 9, "apprentice_right": 1, "champion_right": 1, "unresolved_disagreement": 1 },
          "comparison": {
            "apprentice_right": 1, "champion_right": 1, "legacy_apprentice_right": 2,
            "decisive": 2, "min_decisive": 10, "p_value": 1, "verdict": "insufficient_data"
          },
          "by_champion_answer": { "answer": { "calls": 11 }, "none": { "calls": 1 } },
          "by_apprentice_confidence": { "high": { "calls": 12 } }
        }
        """;

    private const string ExampleJson = """
        {
          "log_id": "xwjm0lgsdmy4", "call_id": "receipt-match:1:uuid", "created_at": "2026-12-01T10:00:00Z",
          "category": "apprentice_right", "agree": false, "apprentice_answer": "lit_a", "champion_answer": null,
          "apprentice_confidence": 0.99, "human_answer": "lit_a", "evidence": "structured", "human_feedback_id": "k2mq8vnd5r1x"
        }
        """;

    private const string UnlabelledExampleJson = """
        {
          "log_id": "b", "call_id": "c", "created_at": "2026-12-02T10:00:00Z", "category": "agreement_unlabelled",
          "agree": true, "apprentice_answer": null, "champion_answer": null, "apprentice_confidence": null,
          "human_answer": null, "evidence": null, "human_feedback_id": null
        }
        """;

    private static string Body(string summary = SummaryJson, params string[] examples) =>
        "{\"summary\":" + summary + ",\"examples\":[" + string.Join(",", examples) + "]}";

    private static FakeHandler Api(string json, int status = 200, params (string, string)[] headers) =>
        new() { Responder = (_, _) => FakeHandler.Json(status, json, headers) };

    private static ApprenticeComparisonService Service(FakeHandler api, bool dryRun = false) => new(Config(api, dryRun));

    [Fact]
    public void TargetsTheApprenticeComparisonsCollection() =>
        Assert.Equal("https://coolhand.test/api/v2/apprentice_comparisons", Service(new FakeHandler()).ApiEndpoint);

    [Fact]
    public async Task SendsNoQueryStringByDefaultAndTheKeyAsAGet()
    {
        var api = Api(Body());
        await Service(api).GetApprenticeComparisonAsync();
        var request = api.Requests.Single();
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("/api/v2/apprentice_comparisons", request.Uri.PathAndQuery);
        Assert.Equal(Key, request.Header("x-api-key"));
        Assert.Equal("application/json", request.Header("accept"));
    }

    [Fact]
    public async Task MapsEveryOptionToItsWireNameSendingThePageSizeAsPer()
    {
        var api = Api(Body());
        await Service(api).GetApprenticeComparisonAsync(new ApprenticeComparisonParams
        {
            WorkloadId = "abc123",
            Since = "2026-11-01T00:00:00+02:00",
            Until = new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.FromHours(3)),
            Category = ApprenticeComparisonCategory.UnresolvedDisagreement,
            AnswerKey = "ledger_item_id",
            Page = 2,
            Per = 50,
        });
        Assert.Equal("?workload_id=abc123&since=2026-11-01T00%3A00%3A00%2B02%3A00&until=2026-12-01T00%3A00%3A00.000Z"
                     + "&category=unresolved_disagreement&answer_key=ledger_item_id&page=2&per=50", api.Requests.Single().Uri.Query);
    }

    [Theory]
    [InlineData(ApprenticeComparisonCategory.BothRight, "both_right")]
    [InlineData(ApprenticeComparisonCategory.ApprenticeRight, "apprentice_right")]
    [InlineData(ApprenticeComparisonCategory.ChampionRight, "champion_right")]
    [InlineData(ApprenticeComparisonCategory.BothWrong, "both_wrong")]
    [InlineData(ApprenticeComparisonCategory.WeakNegative, "weak_negative")]
    [InlineData(ApprenticeComparisonCategory.UnresolvedDisagreement, "unresolved_disagreement")]
    [InlineData(ApprenticeComparisonCategory.AgreementUnlabelled, "agreement_unlabelled")]
    public async Task EveryCategoryIsSentUnderItsWireName(ApprenticeComparisonCategory category, string wire)
    {
        var api = Api(Body());
        await Service(api).GetApprenticeComparisonAsync(new ApprenticeComparisonParams { Category = category });
        Assert.Equal("?category=" + wire, api.Requests.Single().Uri.Query);
    }

    [Fact]
    public async Task OmitsOptionsThatAreNotGiven()
    {
        var api = Api(Body());
        await Service(api).GetApprenticeComparisonAsync(new ApprenticeComparisonParams { Category = ApprenticeComparisonCategory.BothRight });
        Assert.Equal("?category=both_right", api.Requests.Single().Uri.Query);
        Assert.DoesNotContain("per_page", api.Requests.Single().Uri.Query);
    }

    [Fact]
    public async Task ReturnsTheTypedSummaryAndExamplesWithPaginationFromTheHeaders()
    {
        var api = Api(Body(SummaryJson, ExampleJson, UnlabelledExampleJson), 200,
            ("X-Page", "2"), ("X-Per-Page", "5"), ("X-Total-Count", "12"), ("X-Total-Pages", "3"));
        var result = await Service(api).GetApprenticeComparisonAsync(new ApprenticeComparisonParams { Page = 2, Per = 5 });

        var summary = result.Summary;
        Assert.Equal("ledger_item_id", summary.AnswerKey);
        Assert.Equal(new DateTimeOffset(2026, 11, 9, 0, 0, 0, TimeSpan.Zero), summary.Window.From);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 0, 0, 0, 123, TimeSpan.FromHours(2)), summary.Window.To);
        Assert.Equal(12, summary.Calls);
        Assert.Equal(1, summary.CallsWithoutAnswerKey);
        Assert.Equal(0.75, summary.AgreementRate);
        Assert.Equal(3, summary.Disagreements);
        Assert.Equal(0.6667, summary.LabelCoverage);
        Assert.True(summary.Truncated);
        Assert.Equal(9, summary.Counts["both_right"]);
        Assert.Equal(4, summary.Counts.Count);
        Assert.Equal(1, summary.Comparison.ApprenticeRight);
        Assert.Equal(1, summary.Comparison.ChampionRight);
        Assert.Equal(2, summary.Comparison.LegacyApprenticeRight);
        Assert.Equal(2, summary.Comparison.Decisive);
        Assert.Equal(10, summary.Comparison.MinDecisive);
        Assert.Equal(1.0, summary.Comparison.PValue);
        Assert.Equal(ApprenticeComparisonVerdict.InsufficientData, summary.Comparison.Verdict);
        Assert.Equal(11, summary.ByChampionAnswer["answer"]!["calls"]!.GetValue<int>());
        Assert.Equal(12, summary.ByApprenticeConfidence["high"]!["calls"]!.GetValue<int>());

        Assert.Equal(2, result.Examples.Count);
        var first = result.Examples[0];
        Assert.Equal("xwjm0lgsdmy4", first.LogId);
        Assert.Equal("receipt-match:1:uuid", first.CallId);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero), first.CreatedAt);
        Assert.Equal(ApprenticeComparisonCategory.ApprenticeRight, first.Category);
        Assert.False(first.Agree);
        Assert.Equal("lit_a", first.ApprenticeAnswer);
        Assert.Null(first.ChampionAnswer);
        Assert.Equal(0.99, first.ApprenticeConfidence);
        Assert.Equal("lit_a", first.HumanAnswer);
        Assert.Equal(ApprenticeComparisonEvidence.Structured, first.Evidence);
        Assert.Equal("k2mq8vnd5r1x", first.HumanFeedbackId);
        var second = result.Examples[1];
        Assert.Equal(ApprenticeComparisonCategory.AgreementUnlabelled, second.Category);
        Assert.True(second.Agree);
        Assert.Null(second.ApprenticeAnswer);
        Assert.Null(second.ApprenticeConfidence);
        Assert.Null(second.Evidence);
        Assert.Null(second.HumanFeedbackId);

        Assert.Equal(new Pagination(2, 5, 12, 3, true, true), result.Pagination);
    }

    [Fact]
    public async Task ReadsTheLegacyEvidenceAndEveryVerdict()
    {
        var verdicts = new[] { "insufficient_data", "no_difference", "apprentice_better", "champion_better" };
        foreach (var verdict in verdicts)
        {
            var api = Api(Body(SummaryJson.Replace("\"insufficient_data\"", "\"" + verdict + "\""), ExampleJson.Replace("structured", "legacy")));
            var result = await Service(api).GetApprenticeComparisonAsync();
            Assert.Equal(verdict, ToWire(result.Summary.Comparison.Verdict));
            Assert.Equal(ApprenticeComparisonEvidence.Legacy, result.Examples[0].Evidence);
        }

        static string ToWire(ApprenticeComparisonVerdict v) => System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(v.ToString());
    }

    [Fact]
    public async Task ReturnsAWindowWithNoCallsAsANormalResult()
    {
        const string empty = """
            {
              "answer_key": null, "window": { "from": "2020-01-01T00:00:00Z", "to": "2020-01-02T00:00:00Z" },
              "calls": 0, "calls_without_answer_key": 0, "agreement_rate": null, "disagreements": 0, "label_coverage": null,
              "truncated": false, "counts": {},
              "comparison": { "apprentice_right": 0, "champion_right": 0, "legacy_apprentice_right": 0, "decisive": 0,
                              "min_decisive": 10, "p_value": 1.0, "verdict": "insufficient_data" },
              "by_champion_answer": {}, "by_apprentice_confidence": {}
            }
            """;
        var api = Api(Body(empty), 200, ("X-Page", "1"), ("X-Per-Page", "25"), ("X-Total-Count", "0"), ("X-Total-Pages", "0"));
        var result = await Service(api).GetApprenticeComparisonAsync();
        Assert.Equal(0, result.Summary.Calls);
        Assert.Null(result.Summary.AnswerKey);
        Assert.Null(result.Summary.AgreementRate);
        Assert.Null(result.Summary.LabelCoverage);
        Assert.Empty(result.Summary.Counts);
        Assert.Empty(result.Examples);
        Assert.Equal(0, result.Pagination.TotalCount);
        Assert.False(result.Pagination.HasNextPage);
    }

    [Fact]
    public async Task FallsBackToTheRequestedPageWhenTheServerSendsNoPaginationHeaders()
    {
        var api = Api(Body(SummaryJson, ExampleJson));
        var result = await Service(api).GetApprenticeComparisonAsync(new ApprenticeComparisonParams { Page = 3, Per = 10 });
        Assert.Equal(3, result.Pagination.CurrentPage);
        Assert.Equal(10, result.Pagination.PerPage);
        Assert.Equal(21, result.Pagination.TotalCount);
        Assert.False(result.Pagination.HasNextPage);
    }

    [Fact]
    public async Task A401ThrowsAnHttpExceptionCarryingTheStatus()
    {
        var error = await Assert.ThrowsAsync<CoolhandHttpException>(() =>
            Service(Api("{\"error\":\"Invalid API key\"}", 401)).GetApprenticeComparisonAsync());
        Assert.Equal(401, error.StatusCode);
    }

    [Fact]
    public async Task A422ThrowsAnHttpExceptionCarryingTheFieldErrors()
    {
        var error = await Assert.ThrowsAsync<CoolhandHttpException>(() =>
            Service(Api("{\"errors\":{\"category\":[\"is not included in the list\"]}}", 422)).GetApprenticeComparisonAsync());
        Assert.Equal(422, error.StatusCode);
        Assert.Contains("is not included in the list", error.Message);
    }

    [Fact]
    public async Task A504ThrowsAnHttpExceptionCarryingTheStatus()
    {
        var json = "{\"errors\":{\"system\":[\"The comparison took too long; try a shorter window or a workload_id\"]}}";
        var error = await Assert.ThrowsAsync<CoolhandHttpException>(() => Service(Api(json, 504)).GetApprenticeComparisonAsync());
        Assert.Equal(504, error.StatusCode);
        Assert.Contains("shorter window", error.Message);
    }

    [Fact]
    public async Task MasksTheKeyIfAProxyEchoesItBackInAnErrorBody()
    {
        var error = await Assert.ThrowsAsync<CoolhandHttpException>(() =>
            Service(Api("bad key " + Key, 401)).GetApprenticeComparisonAsync());
        Assert.DoesNotContain(Key, error.Message);
        Assert.Contains("[redacted]", error.Message);
    }

    [Theory]
    [InlineData("<html>502 Bad Gateway</html>")]
    [InlineData("[]")]
    [InlineData("{\"summary\":{},\"examples\":[]}")]
    [InlineData("{\"examples\":[]}")]
    public async Task ABodyThatIsNotTheDocumentedShapeThrowsRatherThanReturningAHalfParsedObject(string body)
    {
        await Assert.ThrowsAsync<CoolhandException>(() => Service(Api(body)).GetApprenticeComparisonAsync());
    }

    [Fact]
    public async Task AnUnknownCategoryInAResponseIsNotSilentlyMapped()
    {
        var api = Api(Body(SummaryJson, ExampleJson.Replace("apprentice_right", "something_new")));
        await Assert.ThrowsAsync<CoolhandException>(() => Service(api).GetApprenticeComparisonAsync());
    }

    [Fact]
    public void AnUndefinedCategoryIsRejectedSynchronouslyBeforeAnyRequest()
    {
        var api = new FakeHandler();
        Assert.Throws<ArgumentException>(() =>
        {
            _ = Service(api).GetApprenticeComparisonAsync(new ApprenticeComparisonParams { Category = (ApprenticeComparisonCategory)99 });
        });
        Assert.Empty(api.Requests);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void ABlankStringBoundIsRejected(string? text) => Assert.Throws<ArgumentException>(() => new TimeBound(text!));

    [Fact]
    public async Task ADryRunStillIssuesTheRequestBecauseItIsARead()
    {
        var api = Api(Body());
        await Service(api, dryRun: true).GetApprenticeComparisonAsync();
        Assert.Single(api.Requests);
    }

    [Fact]
    public async Task TheClientFacadeDelegatesWithTheSameOptions()
    {
        await using var fake = new FakeCoolhand();
        fake.Api.Responder = (_, _) => FakeHandler.Json(200, Body(SummaryJson, ExampleJson), ("X-Total-Count", "12"));
        var result = await fake.Client.GetApprenticeComparisonAsync(new ApprenticeComparisonParams { WorkloadId = "abc123", Per = 5 });
        Assert.Equal("?workload_id=abc123&per=5", fake.Api.Requests.Single().Uri.Query);
        Assert.Single(result.Examples);
        Assert.Equal(12, result.Pagination.TotalCount);
    }

    [Fact]
    public async Task ACancelledTokenThrowsOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service(Api(Body())).GetApprenticeComparisonAsync(null, cts.Token));
    }

    [Fact]
    public void AnObjectTypedBreakdownIsTheOnlyOpenEndedPart() =>
        Assert.All(typeof(ApprenticeComparisonSummary).GetProperties().Where(p => p.PropertyType == typeof(JsonObject)),
            p => Assert.StartsWith("By", p.Name));
}
