using System.Text.Json.Nodes;
using CoolhandLabs.Models;
using CoolhandLabs.Services;
using CoolhandLabs.Tests.Support;

namespace CoolhandLabs.Tests;

[Collection("global")]
public class ExperimentServiceTests
{
    private const string Arms =
        "[{\"key\":\"control\",\"name\":\"Control\",\"role\":\"champion\",\"arm_type\":\"template\",\"template_id\":\"tpl_1\",\"declared\":null},"
        + "{\"key\":\"short\",\"name\":\"short\",\"role\":\"challenger\",\"arm_type\":\"metadata_tag\",\"template_id\":null,"
        + "\"declared\":{\"experiment\":{\"key\":\"checkout-copy\",\"arm\":\"short\"}}}]";

    private const string Summary =
        "{\"id\":\"exp_1\",\"key\":\"checkout-copy\",\"name\":\"Shorter copy\",\"hypothesis\":null,\"kind\":\"custom\",\"origin\":\"api\","
        + "\"status\":\"running\",\"primary_metric\":\"feedback\",\"workload_id\":null,\"started_at\":\"2026-12-01T00:00:00Z\","
        + "\"evaluate_at\":\"2026-12-21T00:00:00Z\",\"ended_at\":null,\"evaluated_at\":null,\"verdict\":null,\"recommended_arm_key\":null,"
        + "\"arms\":" + Arms + "}";

    private const string Revisions =
        "[{\"fingerprint\":\"3f9a\",\"status\":\"running\",\"traffic_percent\":20.0,\"registered_at\":\"2026-12-01T00:00:00Z\",\"ended_at\":null}]";

    private static readonly string Detail = Summary.TrimEnd('}') + ",\"result\":{\"window\":{\"days\":7},\"metrics\":{}},\"revisions\":" + Revisions + "}";

    private const string IngestStatus =
        "{\"key\":\"TicketTriage#call/haiku\",\"status\":\"running\",\"started_at\":\"2026-12-01T00:00:00Z\",\"evaluate_at\":\"2026-12-21T00:00:00Z\","
        + "\"ended_at\":null,\"revisions\":" + Revisions + "}";

    private static readonly AsyncLocal<string?> Ambient = new();

    private static ServiceConfig Config(HttpMessageHandler api, bool dryRun = false, bool silent = true, TimeSpan? timeout = null) =>
        new() { ApiKey = "ch_key", BaseUrl = "https://coolhand.test", HttpMessageHandler = api, DryRun = dryRun, Silent = silent, RequestTimeout = timeout };

    private static FakeHandler Answer(int status, string json, params (string, string)[] headers) =>
        new() { Responder = (_, _) => FakeHandler.Json(status, json, headers) };

    [Fact]
    public void TargetsTheExperimentsEndpoint() =>
        Assert.Equal("https://coolhand.test/api/v2/experiments", new ExperimentService(Config(new FakeHandler())).ApiEndpoint);

    [Fact]
    public async Task ListSendsTheFiltersAndReadsTypedExperimentsAndPagination()
    {
        var api = Answer(200, "[" + Summary + "]", ("X-Page", "2"), ("X-Per-Page", "50"), ("X-Total-Count", "51"), ("X-Total-Pages", "2"));
        var page = await new ExperimentService(Config(api)).ListExperimentsAsync(new ListExperimentsParams
        {
            Status = "running", Origin = "api", Kind = "custom", WorkloadId = "wkl_1", Page = 2, Per = 50,
        });
        var request = api.Requests.Single();
        Assert.Equal("/api/v2/experiments?status=running&origin=api&kind=custom&workload_id=wkl_1&page=2&per=50", request.Uri.PathAndQuery);
        Assert.Equal("ch_key", request.Header("X-API-Key"));
        Assert.Equal(new Pagination(2, 50, 51, 2, false, true), page.Pagination);
        var experiment = page.Items.Single();
        Assert.Equal("exp_1", experiment.Id);
        Assert.Equal("checkout-copy", experiment.Key);
        Assert.Null(experiment.Hypothesis);
        Assert.Equal("feedback", experiment.PrimaryMetric);
        Assert.Equal("2026-12-21T00:00:00Z", experiment.EvaluateAt);
        Assert.Null(experiment.Result);
        Assert.Null(experiment.Revisions);
        Assert.Equal(new ExperimentArm("control", "Control", "champion", "template", "tpl_1", null), experiment.Arms[0]);
        Assert.Equal(new DeclaredExperiment("checkout-copy", "short"), experiment.Arms[1].Declared);
    }

    [Fact]
    public async Task ListSendsQAmongTheOtherFiltersAndEncodesIt()
    {
        var api = Answer(200, "[]");
        await new ExperimentService(Config(api)).ListExperimentsAsync(new ListExperimentsParams { Status = "running", Q = "a b&c#d", Page = 1 });
        Assert.Equal("/api/v2/experiments?status=running&q=a+b%26c%23d&page=1", api.Requests.Single().Uri.PathAndQuery);
    }

    [Fact]
    public async Task ListLeavesLiveOffTheListedArms()
    {
        var experiment = (await new ExperimentService(Config(Answer(200, "[" + Summary + "]"))).ListExperimentsAsync()).Items.Single();
        Assert.All(experiment.Arms, arm => Assert.Null(arm.Live));
    }

    private const string FullLive =
        "{\"as_of\":\"2026-12-09T14:02:31Z\",\"exposures\":120,\"first_exposure_at\":\"2026-12-01T09:20:00Z\",\"latest_exposure_at\":\"2026-12-09T13:59:12Z\","
        + "\"calls\":118,\"failures\":3,\"cost\":{\"n\":112,\"total\":0.4704,\"mean\":0.0042,\"coverage\":0.9739},"
        + "\"latency_ms\":{\"n\":115,\"total\":212750,\"mean\":1850,\"coverage\":1}}";

    private const string EmptyLive =
        "{\"as_of\":\"2026-12-09T14:02:31Z\",\"exposures\":null,\"first_exposure_at\":null,\"latest_exposure_at\":null,\"calls\":0,\"failures\":0,"
        + "\"cost\":{\"n\":0,\"total\":null,\"mean\":null,\"coverage\":null},\"latency_ms\":{\"n\":0,\"total\":null,\"mean\":null,\"coverage\":null}}";

    private static string DetailWithLive(params string[] lives) =>
        Summary.Replace(Arms, "[" + string.Join(",", lives.Select((live, i) =>
            "{\"key\":\"arm" + i + "\",\"name\":\"Arm\",\"role\":\"" + (i == 0 ? "champion" : "challenger") + "\",\"arm_type\":\"template\",\"template_id\":null,\"declared\":null,\"live\":" + live + "}")) + "]");

    [Fact]
    public async Task GetReadsEachArmsLiveTraffic()
    {
        var experiment = await new ExperimentService(Config(Answer(200, DetailWithLive(FullLive, EmptyLive)))).GetExperimentAsync("exp_1");
        Assert.Equal(
            new ExperimentArmLive("2026-12-09T14:02:31Z", 120, "2026-12-01T09:20:00Z", "2026-12-09T13:59:12Z", 118, 3,
                new ExperimentLiveStat(112, 0.4704, 0.0042, 0.9739), new ExperimentLiveStat(115, 212750, 1850, 1)),
            experiment.Arms[0].Live);
        Assert.Equal("arm0", experiment.Arms[0].Key);
        Assert.NotNull(experiment.Raw["arms"]![0]!["live"]);
    }

    [Fact]
    public async Task LiveKeepsTheNullableFieldsNullAndZeroExposuresDistinctFromNull()
    {
        var live = (await new ExperimentService(Config(Answer(200, DetailWithLive(EmptyLive)))).GetExperimentAsync("exp_1")).Arms[0].Live!;
        Assert.Null(live.Exposures);
        Assert.Null(live.FirstExposureAt);
        Assert.Null(live.LatestExposureAt);
        Assert.Equal(0, live.Calls);
        Assert.Equal(new ExperimentLiveStat(0, null, null, null), live.Cost);
        Assert.Equal(new ExperimentLiveStat(0, null, null, null), live.LatencyMs);

        var zero = (await new ExperimentService(Config(Answer(200, DetailWithLive(EmptyLive.Replace("\"exposures\":null", "\"exposures\":0")))))
            .GetExperimentAsync("exp_1")).Arms[0].Live!;
        Assert.Equal(0, zero.Exposures);
    }

    [Fact]
    public async Task LiveIsNullWhenTheServerLeavesOutARequiredField()
    {
        var experiment = await new ExperimentService(Config(Answer(200, DetailWithLive(FullLive.Replace("\"calls\":118,", ""), "{}", "null")))).GetExperimentAsync("exp_1");
        Assert.All(experiment.Arms, arm => Assert.Null(arm.Live));
    }

    [Theory]
    [InlineData("\"cost\":{\"n\":112,\"total\":0.4704,\"mean\":0.0042,\"coverage\":0.9739},", "")]
    [InlineData("\"latency_ms\":{\"n\":115,\"total\":212750,\"mean\":1850,\"coverage\":1}", "\"latency_ms\":\"n/a\"")]
    [InlineData("\"cost\":{\"n\":112,", "\"cost\":{")]
    [InlineData("\"calls\":118", "\"calls\":118.5")]
    public async Task LiveIsNullWhenACostOrLatencyStatOrACountIsMissingOrMalformed(string find, string replacement)
    {
        Assert.Contains(find, FullLive);
        var experiment = await new ExperimentService(Config(Answer(200, DetailWithLive(FullLive.Replace(find, replacement))))).GetExperimentAsync("exp_1");
        Assert.Null(experiment.Arms[0].Live);
    }

    [Fact]
    public async Task LiveKeepsFieldsTheDefinitionDoesNotDeclareInRaw()
    {
        var extended = FullLive.Replace("\"calls\":118", "\"p95_ms\":4100,\"calls\":118").Replace("\"cost\":{", "\"cost\":{\"currency\":\"USD\",");
        var experiment = await new ExperimentService(Config(Answer(200, DetailWithLive(extended)))).GetExperimentAsync("exp_1");
        Assert.Equal(118, experiment.Arms[0].Live!.Calls);
        Assert.Equal(4100, (int)experiment.Raw["arms"]![0]!["live"]!["p95_ms"]!);
        Assert.Equal("USD", (string)experiment.Raw["arms"]![0]!["live"]!["cost"]!["currency"]!);
    }

    [Fact]
    public async Task LiveIsOnEveryDetailShapedResponse()
    {
        var detail = DetailWithLive(FullLive, EmptyLive);
        var api = Answer(200, detail);
        var service = new ExperimentService(Config(api));
        var byKey = await service.GetExperimentByKeyAsync("checkout-copy");
        api.Responder = (_, _) => FakeHandler.Json(201, detail);
        var registered = await service.RegisterExperimentAsync(new RegisterExperimentParams("checkout-copy", "n", DateTimeOffset.UtcNow.AddDays(1),
            new[] { new RegisterExperimentArm("arm0", "champion"), new RegisterExperimentArm("arm1", "challenger") }));
        api.Responder = (_, _) => FakeHandler.Json(200, detail);
        var updated = await service.UpdateExperimentAsync("exp_1", new UpdateExperimentParams { Name = "n2" });
        Assert.Equal(118, byKey.Arms[0].Live!.Calls);
        Assert.Equal(118, registered!.Arms[0].Live!.Calls);
        Assert.Equal(118, updated!.Arms[0].Live!.Calls);
    }

    [Fact]
    public async Task ListWithoutParamsSendsNoQueryAndAnUnknownFilterIsA422()
    {
        var api = Answer(200, "[]");
        Assert.Empty((await new ExperimentService(Config(api)).ListExperimentsAsync()).Items);
        Assert.Equal("/api/v2/experiments", api.Requests.Single().Uri.PathAndQuery);

        api.Responder = (_, _) => FakeHandler.Json(422, "{\"errors\":{\"status\":[\"is not included in the list\"]}}");
        var error = await Assert.ThrowsAsync<CoolhandHttpException>(() =>
            new ExperimentService(Config(api)).ListExperimentsAsync(new ListExperimentsParams { Status = "paused" }));
        Assert.Equal(422, error.StatusCode);
    }

    [Fact]
    public async Task GetReturnsTheDetailWithResultAndRevisions()
    {
        var api = Answer(200, Detail);
        var experiment = await new ExperimentService(Config(api)).GetExperimentAsync("exp_1");
        Assert.Equal("/api/v2/experiments/exp_1", api.Requests.Single().Uri.AbsolutePath);
        Assert.Equal(7, experiment.Result!["window"]!["days"]!.GetValue<int>());
        Assert.Equal(new ExperimentRevision("3f9a", "running", 20.0, "2026-12-01T00:00:00Z", null), experiment.Revisions!.Single());
        Assert.Equal("exp_1", experiment.Raw["id"]!.GetValue<string>());

        api.Responder = (_, _) => FakeHandler.Json(404, "{\"errors\":{\"base\":[\"not found\"]}}");
        Assert.Equal(404, (await Assert.ThrowsAsync<CoolhandHttpException>(() => new ExperimentService(Config(api)).GetExperimentAsync("exp_x"))).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    public void GetRejectsAnUnusableIdBeforeSending(string id)
    {
        var api = new FakeHandler();
        Assert.Throws<ArgumentException>(() => { _ = new ExperimentService(Config(api)).GetExperimentAsync(id); });
        Assert.Empty(api.Requests);
    }

    [Fact]
    public async Task GetByKeyEncodesEachSegmentAndKeepsTheSlashes()
    {
        var api = Answer(200, Detail);
        await new ExperimentService(Config(api)).GetExperimentByKeyAsync("TicketTriage#call/x?");
        Assert.Equal("/api/v2/experiments/by_key/TicketTriage%23call/x%3F", api.Requests.Single().Uri.AbsolutePath);
    }

    [Theory]
    [InlineData("a/")]
    [InlineData("a//b")]
    [InlineData("a/../b")]
    [InlineData("./a")]
    [InlineData("")]
    public void GetByKeyRefusesAKeyThePathCannotCarry(string key)
    {
        var api = new FakeHandler();
        Assert.Throws<ArgumentException>(() => { _ = new ExperimentService(Config(api)).GetExperimentByKeyAsync(key); });
        Assert.Empty(api.Requests);
    }

    [Fact]
    public async Task RegisterPostsTheExperimentWithIsoTimestampsAndReturnsTheCreatedDetail()
    {
        var api = Answer(201, Detail);
        var created = await new ExperimentService(Config(api)).RegisterExperimentAsync(new RegisterExperimentParams(
            "checkout-copy", "Shorter copy", new DateTimeOffset(2026, 12, 21, 1, 0, 0, TimeSpan.FromHours(1)),
            new[]
            {
                new RegisterExperimentArm("control", "champion") { TemplateId = "tpl_1" },
                new RegisterExperimentArm("short", "challenger") { Name = "Short", TemplateExternalKey = "checkout/short" },
            })
        {
            Hypothesis = "Shorter copy gets better feedback", Kind = "prompt", PrimaryMetric = "feedback",
            StartedAt = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), WorkloadId = "wkl_1",
        });
        var request = api.Requests.Single();
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/api/v2/experiments", request.Uri.AbsolutePath);
        Assert.Equal("{\"experiment\":{\"key\":\"checkout-copy\",\"name\":\"Shorter copy\",\"hypothesis\":\"Shorter copy gets better feedback\","
                     + "\"kind\":\"prompt\",\"primary_metric\":\"feedback\",\"started_at\":\"2026-12-01T00:00:00.000Z\","
                     + "\"evaluate_at\":\"2026-12-21T00:00:00.000Z\",\"workload_id\":\"wkl_1\",\"arms\":["
                     + "{\"key\":\"control\",\"role\":\"champion\",\"template_id\":\"tpl_1\"},"
                     + "{\"key\":\"short\",\"role\":\"challenger\",\"name\":\"Short\",\"template_external_key\":\"checkout/short\"}]}}", request.Body);
        Assert.Equal("exp_1", created!.Id);
    }

    [Fact]
    public async Task RegisterSendsOnlyTheRequiredFieldsWhenNothingElseIsGiven()
    {
        var api = Answer(201, Detail);
        await new ExperimentService(Config(api)).RegisterExperimentAsync(new RegisterExperimentParams(
            "k", "n", new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new[] { new RegisterExperimentArm("a", "champion"), new RegisterExperimentArm("b", "challenger") }));
        Assert.Equal("{\"experiment\":{\"key\":\"k\",\"name\":\"n\",\"evaluate_at\":\"2027-01-01T00:00:00.000Z\",\"arms\":["
                     + "{\"key\":\"a\",\"role\":\"champion\"},{\"key\":\"b\",\"role\":\"challenger\"}]}}", api.Requests.Single().Body);
    }

    [Fact]
    public async Task RegisterThrowsA422WithTheFieldErrorsAndIsSkippedOnADryRun()
    {
        var parameters = new RegisterExperimentParams("auto-x", "n", DateTimeOffset.UtcNow, new[] { new RegisterExperimentArm("a", "champion") });
        var api = Answer(422, "{\"errors\":{\"arms\":[\"needs at least 2\"]}}");
        var error = await Assert.ThrowsAsync<CoolhandHttpException>(() => new ExperimentService(Config(api)).RegisterExperimentAsync(parameters));
        Assert.Equal(422, error.StatusCode);
        Assert.Contains("needs at least 2", error.Message);

        var dry = new FakeHandler();
        Assert.Null(await new ExperimentService(Config(dry, dryRun: true)).RegisterExperimentAsync(parameters));
        Assert.Empty(dry.Requests);
        Assert.Throws<ArgumentException>(() => { _ = new ExperimentService(Config(dry)).RegisterExperimentAsync(parameters with { Arms = null! }); });
    }

    [Fact]
    public void RegisterAndUpdateRejectMissingParametersOrANullArmBeforeSending()
    {
        var api = new FakeHandler();
        var service = new ExperimentService(Config(api));
        var arms = new[] { new RegisterExperimentArm("a", "champion"), null! };
        Assert.ThrowsAny<ArgumentException>(() => { _ = service.RegisterExperimentAsync(null!); });
        Assert.Throws<ArgumentException>(() =>
        {
            _ = service.RegisterExperimentAsync(new RegisterExperimentParams("k", "n", DateTimeOffset.UtcNow, arms));
        });
        Assert.ThrowsAny<ArgumentException>(() => { _ = service.UpdateExperimentAsync("exp_1", null!); });
        Assert.Contains("at least one field",
            Assert.Throws<ArgumentException>(() => { _ = service.UpdateExperimentAsync("exp_1", new UpdateExperimentParams()); }).Message);
        var dryRun = new ExperimentService(Config(api, dryRun: true));
        Assert.Throws<ArgumentException>(() => { _ = dryRun.UpdateExperimentAsync("exp_1", new UpdateExperimentParams()); });
        Assert.Empty(api.Requests);
    }

    [Fact]
    public void ARevisionWithANullTrafficPercentReadsAsNull()
    {
        var revision = ExperimentRevision.FromJson(JsonNode.Parse(
            "{\"fingerprint\":\"3f9a\",\"status\":\"running\",\"traffic_percent\":null,\"registered_at\":null,\"ended_at\":null}"), knownStatusOnly: true);
        Assert.Equal(new ExperimentRevision("3f9a", "running", null, null, null), revision);
    }

    [Fact]
    public async Task GetKeepsARevisionWithAStatusTheSdkDoesNotKnowYet()
    {
        var detail = Detail.Replace(Revisions,
            "[{\"fingerprint\":\"3f9a\",\"status\":\"paused\",\"traffic_percent\":20.0},{\"status\":\"running\"}]", StringComparison.Ordinal);
        var experiment = await new ExperimentService(Config(Answer(200, detail))).GetExperimentAsync("exp_1");
        Assert.Equal(new ExperimentRevision("3f9a", "paused", 20.0, null, null), experiment.Revisions!.Single());
    }

    [Fact]
    public async Task UpdatePatchesOnlyTheGivenFields()
    {
        var api = Answer(200, Detail);
        var updated = await new ExperimentService(Config(api)).UpdateExperimentAsync("exp_1", new UpdateExperimentParams
        {
            Status = "concluded", EvaluateAt = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero),
        });
        var request = api.Requests.Single();
        Assert.Equal(HttpMethod.Patch, request.Method);
        Assert.Equal("/api/v2/experiments/exp_1", request.Uri.AbsolutePath);
        Assert.Equal("{\"experiment\":{\"evaluate_at\":\"2026-12-02T00:00:00.000Z\",\"status\":\"concluded\"}}", request.Body);
        Assert.Equal("exp_1", updated!.Id);

        api.Responder = (_, _) => FakeHandler.Json(422, "{\"errors\":{\"status\":[\"can't be reopened\"]}}");
        Assert.Equal(422, (await Assert.ThrowsAsync<CoolhandHttpException>(() =>
            new ExperimentService(Config(api)).UpdateExperimentAsync("exp_1", new UpdateExperimentParams { Status = "cancelled" }))).StatusCode);
    }

    [Fact]
    public async Task UpdateRejectsABlankIdEvenOnADryRunAndOtherwiseSkipsTheDryRun()
    {
        var api = new FakeHandler();
        var service = new ExperimentService(Config(api, dryRun: true));
        Assert.Throws<ArgumentException>(() => { _ = service.UpdateExperimentAsync(" ", new UpdateExperimentParams { Name = "x" }); });
        Assert.Null(await service.UpdateExperimentAsync("exp_1", new UpdateExperimentParams { Name = "x" }));
        Assert.Empty(api.Requests);
    }

    // ------------------------------------------------------------------ ExperimentStatusAsync

    [Fact]
    public void StatusWaitsFiveSecondsByDefault() =>
        Assert.Equal(TimeSpan.FromSeconds(5), new ExperimentService(Config(new FakeHandler())).StatusTimeout);

    [Fact]
    public async Task StatusReadsTheIngestKeyBody()
    {
        var api = Answer(200, IngestStatus, ("Cache-Control", "max-age=60, private"));
        var status = await new ExperimentService(Config(api)).ExperimentStatusAsync("TicketTriage#call/haiku");
        Assert.Equal("/api/v2/experiments/by_key/TicketTriage%23call/haiku", api.Requests.Single().Uri.AbsolutePath);
        Assert.Equal("running", status!.Status);
        Assert.Equal("2026-12-01T00:00:00Z", status.StartedAt);
        Assert.Null(status.EndedAt);
        Assert.Equal(new ExperimentRevision("3f9a", "running", 20.0, "2026-12-01T00:00:00Z", null), status.Revisions.Single());
    }

    [Fact]
    public async Task StatusProjectsThePrivateKeyDetailOntoTheSameFields()
    {
        var status = await new ExperimentService(Config(Answer(200, Detail))).ExperimentStatusAsync("checkout-copy");
        Assert.Equal("checkout-copy", status!.Key);
        Assert.Equal("2026-12-21T00:00:00Z", status.EvaluateAt);
        Assert.Single(status.Revisions);
    }

    [Fact]
    public async Task StatusIsNullOnA404WithoutWarning()
    {
        using var logs = new LogCapture();
        var api = Answer(404, "{\"errors\":{\"base\":[\"not found\"]}}");
        Assert.Null(await new ExperimentService(Config(api, silent: false)).ExperimentStatusAsync("unknown"));
        Assert.DoesNotContain("experimentStatus", logs.All);
    }

    [Theory]
    [InlineData(500, "{\"error\":\"boom\"}")]
    [InlineData(200, "not json")]
    [InlineData(200, "{\"key\":\"k\",\"status\":\"paused\",\"started_at\":\"x\",\"evaluate_at\":\"y\"}")]
    [InlineData(200, "{\"key\":\"k\",\"status\":\"running\",\"started_at\":\"x\",\"evaluate_at\":\"y\",\"revisions\":[{\"status\":\"running\"}]}")]
    [InlineData(200, "{\"key\":\"k\",\"status\":\"running\",\"started_at\":\"x\",\"evaluate_at\":\"y\",\"revisions\":[{\"fingerprint\":\"a\",\"status\":\"paused\"}]}")]
    public async Task StatusIsNullAndWarnsOnAServerErrorOrABadBody(int code, string body)
    {
        using var logs = new LogCapture();
        Assert.Null(await new ExperimentService(Config(Answer(code, body), silent: false)).ExperimentStatusAsync("k"));
        Assert.Contains("experimentStatus(\"k\")", logs.All);
    }

    [Fact]
    public async Task StatusIsNullOnANetworkErrorAndNeverPutsTheApiKeyInTheWarning()
    {
        using var logs = new LogCapture();
        var api = new FakeHandler { Responder = (_, _) => throw new HttpRequestException("refused for ch_key") };
        Assert.Null(await new ExperimentService(Config(api, silent: false)).ExperimentStatusAsync("k"));
        Assert.Contains("failed", logs.All);
        Assert.DoesNotContain("ch_key", logs.All);
    }

    [Theory]
    [InlineData("a//b")]
    [InlineData("a/../b")]
    [InlineData("")]
    [InlineData(null)]
    public async Task StatusIsNullForAnUnusableKeyWithoutSending(string? key)
    {
        var api = new FakeHandler();
        Assert.Null(await new ExperimentService(Config(api)).ExperimentStatusAsync(key!));
        Assert.Empty(api.Requests);
    }

    [Fact]
    public async Task StatusGivesUpAtTheRequestTimeoutWhenItIsLowerThanFiveSeconds()
    {
        var started = DateTime.UtcNow;
        Assert.Null(await new ExperimentService(Config(new HangingHandler(), timeout: TimeSpan.FromMilliseconds(100))).ExperimentStatusAsync("k"));
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task StatusGivesUpAtTheStatusTimeout()
    {
        var service = new ExperimentService(Config(new HangingHandler())) { StatusTimeout = TimeSpan.FromMilliseconds(200) };
        var started = DateTime.UtcNow;
        Assert.Null(await service.ExperimentStatusAsync("k"));
        Assert.InRange(DateTime.UtcNow - started, TimeSpan.FromMilliseconds(150), TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task AWriteDropsTheCachedStatusForItsKey()
    {
        var running = IngestStatus.Replace("TicketTriage#call/haiku", "checkout-copy", StringComparison.Ordinal);
        var concluded = Detail.Replace("\"status\":\"running\",\"primary_metric\"", "\"status\":\"concluded\",\"primary_metric\"", StringComparison.Ordinal);
        var answers = new Queue<(int, string)>(new[] { (200, running), (200, concluded), (200, concluded), (201, Detail), (200, running) });
        var api = new FakeHandler { Responder = (_, _) => { var (code, json) = answers.Dequeue(); return FakeHandler.Json(code, json); } };
        var service = new ExperimentService(Config(api));

        Assert.Equal("running", (await service.ExperimentStatusAsync("checkout-copy"))!.Status);
        await service.UpdateExperimentAsync("exp_1", new UpdateExperimentParams { Status = "concluded" });
        Assert.Equal("concluded", (await service.ExperimentStatusAsync("checkout-copy"))!.Status);
        await service.RegisterExperimentAsync(new RegisterExperimentParams("checkout-copy", "n", DateTimeOffset.UtcNow, Array.Empty<RegisterExperimentArm>()));
        Assert.Equal("running", (await service.ExperimentStatusAsync("checkout-copy"))!.Status);
        Assert.Equal(5, api.Requests.Count);
    }

    [Fact]
    public async Task AFailedWriteKeepsTheCachedStatus()
    {
        var running = IngestStatus.Replace("TicketTriage#call/haiku", "checkout-copy", StringComparison.Ordinal);
        var api = Answer(200, running);
        var service = new ExperimentService(Config(api));
        Assert.Equal("running", (await service.ExperimentStatusAsync("checkout-copy"))!.Status);

        api.Responder = (_, _) => FakeHandler.Json(422, "{\"errors\":{\"status\":[\"cannot reopen\"]}}");
        await Assert.ThrowsAsync<CoolhandHttpException>(() => service.UpdateExperimentAsync("exp_1", new UpdateExperimentParams { Status = "running" }));
        await Assert.ThrowsAsync<CoolhandHttpException>(() =>
            service.RegisterExperimentAsync(new RegisterExperimentParams("checkout-copy", "n", DateTimeOffset.UtcNow, Array.Empty<RegisterExperimentArm>())));

        Assert.Equal("running", (await service.ExperimentStatusAsync("checkout-copy"))!.Status);
        Assert.Equal(3, api.Requests.Count);
    }

    [Fact]
    public async Task StatusCachesAnAnswerFor60SecondsAndAFailureFor5()
    {
        var now = 1_000L;
        var api = Answer(200, IngestStatus);
        var service = new ExperimentService(Config(api)) { NowMs = () => now };
        await service.ExperimentStatusAsync("k");
        now += 59_999;
        await service.ExperimentStatusAsync("k");
        Assert.Single(api.Requests);
        now += 1;
        await service.ExperimentStatusAsync("k");
        Assert.Equal(2, api.Requests.Count);

        api.Responder = (_, _) => FakeHandler.Json(404, "{}");
        await service.ExperimentStatusAsync("missing");
        now += 4_999;
        Assert.Null(await service.ExperimentStatusAsync("missing"));
        Assert.Equal(3, api.Requests.Count);
        now += 1;
        await service.ExperimentStatusAsync("missing");
        Assert.Equal(4, api.Requests.Count);
    }

    [Fact]
    public async Task ConcurrentStatusCallsForOneKeyShareARequest()
    {
        var gate = new TaskCompletionSource();
        var api = new FakeHandler { Gate = gate.Task, Responder = (_, _) => FakeHandler.Json(200, IngestStatus) };
        var service = new ExperimentService(Config(api));
        var calls = Enumerable.Range(0, 5).Select(_ => service.ExperimentStatusAsync("k")).ToList();
        gate.SetResult();
        var results = await Task.WhenAll(calls);
        Assert.All(results, r => Assert.Equal("running", r!.Status));
        Assert.Single(api.Requests);
    }

    [Fact]
    public async Task CancellingAStatusWaitThrowsButLeavesTheSharedRequestRunning()
    {
        var gate = new TaskCompletionSource();
        var api = new FakeHandler { Gate = gate.Task, Responder = (_, _) => FakeHandler.Json(200, IngestStatus) };
        var service = new ExperimentService(Config(api));
        using var cts = new CancellationTokenSource();
        var cancelled = service.ExperimentStatusAsync("k", cts.Token);
        var other = service.ExperimentStatusAsync("k");
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        gate.SetResult();
        Assert.Equal("running", (await other)!.Status);
    }

    [Fact]
    public async Task TheStatusFetchDoesNotCarryTheFirstCallersExecutionContext()
    {
        string? seen = "unset";
        var api = new FakeHandler
        {
            Responder = (_, _) =>
            {
                seen = Ambient.Value;
                return FakeHandler.Json(200, IngestStatus);
            },
        };
        var service = new ExperimentService(Config(api));
        Ambient.Value = "caller";
        try
        {
            Assert.Equal("running", (await service.ExperimentStatusAsync("k"))!.Status);
        }
        finally
        {
            Ambient.Value = null;
        }
        Assert.Null(seen);
    }

    [Fact]
    public async Task TheFacadeExposesTheExperimentMethods()
    {
        await using var fake = new FakeCoolhand();
        fake.Api.Responder = (request, _) => FakeHandler.Json(200, request.Method == HttpMethod.Get
            && request.RequestUri!.AbsolutePath.EndsWith("/api/v2/experiments", StringComparison.Ordinal)
                ? "[" + Summary + "]"
                : Detail);
        Assert.Single((await fake.Client.ListExperimentsAsync()).Items);
        Assert.Equal("exp_1", (await fake.Client.GetExperimentAsync("exp_1")).Id);
        Assert.Equal("exp_1", (await fake.Client.GetExperimentByKeyAsync("checkout-copy")).Id);
        Assert.Equal("running", (await fake.Client.ExperimentStatusAsync("checkout-copy"))!.Status);
        Assert.Equal("exp_1", (await fake.Client.UpdateExperimentAsync("exp_1", new UpdateExperimentParams { Name = "n" }))!.Id);
        Assert.Equal("exp_1", (await fake.Client.RegisterExperimentAsync(new RegisterExperimentParams(
            "checkout-copy", "Shorter copy", new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new[] { new RegisterExperimentArm("a", "champion"), new RegisterExperimentArm("b", "challenger") })))!.Id);
        Assert.Equal(HttpMethod.Post, fake.Api.Requests.Last().Method);
        Assert.All(fake.Api.Requests, r => Assert.Equal("ch_test_key", r.Header("X-API-Key")));
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("unreachable");
        }
    }
}
