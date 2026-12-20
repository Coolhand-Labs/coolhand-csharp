using System.Security.Cryptography;
using System.Text.Json.Nodes;
using CoolhandLabs.Internal;
using CoolhandLabs.Models;
using CoolhandLabs.Services;
using CoolhandLabs.Tests.Support;

namespace CoolhandLabs.Tests;

/// <summary>
/// The experiments API against a REAL Coolhand server; nothing here is mocked. Skipped unless
/// COOLHAND_LIVE_BASE_URL is set, plus COOLHAND_LIVE_INGEST_KEY (experiment event reporter, status, tags) or
/// COOLHAND_LIVE_API_KEY (private-key endpoints). Every run reports experiments under fresh keys.
/// </summary>
[Collection("global")]
public class ExperimentsLiveTests
{
    private const string Ingest = "COOLHAND_LIVE_INGEST_KEY";
    private const string InvalidKey = "ch_pub_definitely_not_a_real_key";

    private static ServiceConfig Config(string? key) => new() { ApiKey = key, BaseUrl = LiveFactAttribute.BaseUrl, Silent = false };

    private static string Hex(int bytes) => Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes)).ToLowerInvariant();

    private static string FreshKey() => "CsharpLive#call/run_" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + "_" + Hex(3);

    private static string Iso(DateTimeOffset t) => JsText.IsoTimestamp(t);

    private static JsonObject Registration(string key, string fingerprint) => new()
    {
        ["type"] = "experiment.registered",
        ["experiment_key"] = key,
        ["name"] = "csharp live",
        ["fingerprint"] = fingerprint,
        ["hypothesis"] = new JsonObject { ["text"] = "The challenger is as good for less", ["lowers"] = new JsonArray("cost"), ["holds"] = new JsonArray("correctness") },
        ["window"] = new JsonObject { ["starts_at"] = null, ["ends_at"] = Iso(DateTimeOffset.UtcNow.AddDays(7)) },
        ["unit"] = new JsonObject { ["kind"] = "call" },
        ["traffic_percent"] = 20,
        ["challenger"] = new JsonObject { ["changed"] = new JsonArray("model"), ["settings"] = new JsonObject { ["model"] = "claude-haiku-4-5" } },
        ["squishling_version"] = "0.0.0-live",
        ["sent_at"] = Iso(DateTimeOffset.UtcNow),
    };

    private static JsonObject Exposure(string key, string fingerprint, string arm = "challenger", int unitBucket = 1742) => new()
    {
        ["type"] = "experiment.exposure",
        ["experiment_key"] = key,
        ["fingerprint"] = fingerprint,
        ["arm"] = arm,
        ["unit_bucket"] = unitBucket,
        ["traffic_percent"] = 20,
        ["call_id"] = "call-" + Hex(6),
        ["occurred_at"] = Iso(DateTimeOffset.UtcNow),
        ["facts"] = new JsonObject { ["squished"] = true, ["latency_ms"] = 812 },
    };

    private static IReadOnlyList<string> Warnings(LogCapture logs) =>
        logs.Messages.Where(m => m.Level == CoolhandLogLevel.Warning).Select(m => m.Message).ToList();

    private static async Task Flush(ExperimentEventService events) => Assert.True(await events.FlushAsync(TimeSpan.FromSeconds(30)));

    [LiveFact(Ingest)]
    public async Task RegistersThroughTheEventReporterAndReadsTheStatusBackByKey()
    {
        var key = FreshKey();
        var fingerprint = Hex(6);
        using var logs = new LogCapture();
        var events = new ExperimentEventService(Config(LiveFactAttribute.IngestKey));
        events.Register(Registration(key, fingerprint));
        events.Expose(Exposure(key, fingerprint));
        events.Expose(Exposure(key, fingerprint, "champion", 9000));
        await Flush(events);
        Assert.Empty(Warnings(logs));
        Assert.DoesNotContain("Dropped", logs.All);

        var status = await new ExperimentService(Config(LiveFactAttribute.IngestKey)).ExperimentStatusAsync(key);
        Assert.NotNull(status);
        Assert.Equal(key, status!.Key);
        Assert.Equal("running", status.Status);
        Assert.Null(status.EndedAt);
        Assert.NotEmpty(status.StartedAt);
        Assert.NotEmpty(status.EvaluateAt);
        var revision = Assert.Single(status.Revisions);
        Assert.Equal(fingerprint, revision.Fingerprint);
        Assert.Equal("running", revision.Status);
        Assert.Equal(20.0, revision.TrafficPercent);
        Assert.NotNull(revision.RegisteredAt);
        Assert.Null(revision.EndedAt);
    }

    [LiveFact(Ingest)]
    public async Task ResendingIsSafeADuplicateIsNotARejection()
    {
        var key = FreshKey();
        var fingerprint = Hex(6);
        using var logs = new LogCapture();
        var events = new ExperimentEventService(Config(LiveFactAttribute.IngestKey));
        var once = Exposure(key, fingerprint);
        events.Register(Registration(key, fingerprint));
        events.Expose(once);
        await Flush(events);
        events.Expose(once);
        events.Register(Registration(key, fingerprint));
        await Flush(events);
        Assert.Empty(Warnings(logs));
        Assert.DoesNotContain("Dropped", logs.All);
    }

    [LiveFact(Ingest)]
    public async Task RecordsAnEndingAgainstTheFingerprint()
    {
        var key = FreshKey();
        var fingerprint = Hex(6);
        var events = new ExperimentEventService(Config(LiveFactAttribute.IngestKey));
        var endedAt = Iso(DateTimeOffset.UtcNow);
        events.Register(Registration(key, fingerprint));
        events.Ended(new JsonObject
        {
            ["type"] = "experiment.ended", ["experiment_key"] = key, ["fingerprint"] = fingerprint, ["ended_at"] = endedAt, ["noticed_at"] = endedAt,
        });
        await Flush(events);
        var status = await new ExperimentService(Config(LiveFactAttribute.IngestKey)).ExperimentStatusAsync(key);
        Assert.NotNull(Assert.Single(status!.Revisions).EndedAt);
    }

    [LiveFact(Ingest)]
    public async Task LogsARejectedEventByNameWithoutFailingTheRestOfTheBatch()
    {
        var key = FreshKey();
        var fingerprint = Hex(6);
        using var logs = new LogCapture();
        var events = new ExperimentEventService(Config(LiveFactAttribute.IngestKey));
        events.Register(Registration(key, fingerprint));
        events.Expose(Exposure(key, fingerprint, unitBucket: 20_000));
        await Flush(events);
        var warning = Assert.Single(Warnings(logs));
        Assert.Matches("^\\[coolhand-csharp\\] \\S+ experiment\\.exposure for \".*\" \\(call_id call-[0-9a-f]+\\) was rejected: .*unit_bucket", warning);
        Assert.Equal(key, (await new ExperimentService(Config(LiveFactAttribute.IngestKey)).ExperimentStatusAsync(key))!.Key);
    }

    [LiveFact(Ingest)]
    public async Task StatusIsNullForAnUnknownKey() =>
        Assert.Null(await new ExperimentService(Config(LiveFactAttribute.IngestKey)).ExperimentStatusAsync(FreshKey()));

    [LiveFact(Ingest)]
    public async Task TheIngestKeyIsRefusedTheListWithA401()
    {
        var error = await Assert.ThrowsAsync<CoolhandHttpException>(() => new ExperimentService(Config(LiveFactAttribute.IngestKey)).ListExperimentsAsync());
        Assert.Equal(401, error.StatusCode);
    }

    [LiveFact(Ingest)]
    public async Task SendsAnExperimentTagOnALogWithNoWorkloadOrTemplate()
    {
        var logging = new LoggingService(Config(LiveFactAttribute.IngestKey) with { Silent = true });
        var call = new CallData
        {
            Url = "https://api.openai.com/v1/chat/completions",
            RequestBody = JsonNode.Parse("{\"model\":\"gpt-4o-mini\",\"messages\":[{\"role\":\"user\",\"content\":\"csharp live experiment tag\"}]}"),
            ResponseBody = JsonNode.Parse("{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}"),
            ResponseHeaders = new Dictionary<string, string>(),
            StatusCode = 200,
        };
        var ctx = new DeclaredContext().WithExperiment(FreshKey(), "challenger", Hex(6));
        var result = await Coolhand.WithContextAsync(ctx, () => logging.LogRequestToApiAsync(call, null, CollectionMethod.Manual, declared: Coolhand.CurrentContext));
        Assert.NotNull(result);
        Assert.Empty(result!.Warnings);
    }

    [LiveFact(null)]
    public async Task DropsABatchTheServerRefusesWith401LoggingAnErrorInsteadOfThrowing()
    {
        using var logs = new LogCapture();
        var events = new ExperimentEventService(Config(InvalidKey));
        events.Expose(Exposure(FreshKey(), "abc123"));
        await Flush(events);
        var error = Assert.Single(logs.Messages, m => m.Level == CoolhandLogLevel.Error);
        Assert.Contains("(401)", error.Message);
        Assert.DoesNotContain(InvalidKey, logs.All);
    }

    [LiveFact(null)]
    public async Task StatusIsNullForAnInvalidKey() =>
        Assert.Null(await new ExperimentService(Config(InvalidKey)).ExperimentStatusAsync("anything"));

    [LiveFact]
    public async Task ListsExperimentsWithPaginationFromTheHeaders()
    {
        var page = await new ExperimentService(Config(LiveFactAttribute.ApiKey)).ListExperimentsAsync(new ListExperimentsParams { Per = 2 });
        Assert.True(page.Items.Count <= 2);
        Assert.Equal(2, page.Pagination.PerPage);
        var error = await Assert.ThrowsAsync<CoolhandHttpException>(() =>
            new ExperimentService(Config(LiveFactAttribute.ApiKey)).ListExperimentsAsync(new ListExperimentsParams { Status = "paused" }));
        Assert.Equal(422, error.StatusCode);
    }

    [LiveFact]
    public async Task RegistersReadsByIdAndKeyAndCancelsAnExperiment()
    {
        var service = new ExperimentService(Config(LiveFactAttribute.ApiKey));
        var key = FreshKey();
        var registered = await service.RegisterExperimentAsync(new RegisterExperimentParams(key, "csharp live " + key, DateTimeOffset.UtcNow.AddDays(7),
            new[] { new RegisterExperimentArm("control", "champion"), new RegisterExperimentArm("variant", "challenger") }));
        Assert.Equal(key, registered!.Key);
        Assert.Equal("api", registered.Origin);
        Assert.Equal("running", registered.Status);
        Assert.Equal(key, (await service.GetExperimentAsync(registered.Id!)).Key);
        Assert.Equal(registered.Id, (await service.GetExperimentByKeyAsync(key)).Id);
        Assert.Equal("cancelled", (await service.UpdateExperimentAsync(registered.Id!, new UpdateExperimentParams { Status = "cancelled" }))!.Status);
        Assert.Equal(422, (await Assert.ThrowsAsync<CoolhandHttpException>(() =>
            service.UpdateExperimentAsync(registered.Id!, new UpdateExperimentParams { Status = "concluded" }))).StatusCode);
    }

    [LiveFact]
    public async Task SearchesTheListWithQAndLeavesLiveOffTheListedArms()
    {
        var service = new ExperimentService(Config(LiveFactAttribute.ApiKey));
        var summary = (await service.ListExperimentsAsync(new ListExperimentsParams { Per = 1 })).Items.FirstOrDefault()
            ?? throw new InvalidOperationException("The live client has no experiments to read; this test does not create one.");
        var found = await service.ListExperimentsAsync(new ListExperimentsParams { Q = summary.Key!.ToUpperInvariant() });
        Assert.Contains(found.Items, e => e.Id == summary.Id);
        Assert.All(found.Items.SelectMany(e => e.Arms), arm => Assert.Null(arm.Live));
        Assert.Empty((await service.ListExperimentsAsync(new ListExperimentsParams { Q = "no-such-experiment-" + Hex(6) })).Items);
    }

    [LiveFact]
    public async Task ReturnsEachArmsLiveTrafficOnTheDetailByIdAndByKey()
    {
        var service = new ExperimentService(Config(LiveFactAttribute.ApiKey));
        var summary = (await service.ListExperimentsAsync(new ListExperimentsParams { Per = 1 })).Items.FirstOrDefault()
            ?? throw new InvalidOperationException("The live client has no experiments to read; this test does not create one.");
        foreach (var detail in new[] { await service.GetExperimentAsync(summary.Id!), await service.GetExperimentByKeyAsync(summary.Key!) })
        {
            Assert.NotEmpty(detail.Arms);
            foreach (var live in detail.Arms.Select(arm => arm.Live))
            {
                Assert.NotNull(live);
                Assert.False(string.IsNullOrEmpty(live!.AsOf));
                Assert.True(live.Calls >= live.Failures);
            }
        }
    }

    [LiveFact]
    public async Task FiltersLogsByExperimentKeyAndArm()
    {
        var logging = new LoggingService(Config(LiveFactAttribute.ApiKey) with { Silent = true });
        var unknown = FreshKey();
        Assert.Empty((await logging.SearchLogsAsync(new SearchLogsParams { ExperimentKey = unknown })).Items);
        Assert.Empty((await logging.SearchLogsAsync(new SearchLogsParams { ExperimentKey = unknown, ExperimentArm = "challenger" })).Items);
        Assert.Empty((await logging.SearchLogsAsync(new SearchLogsParams { ExperimentArm = "no-such-arm-" + Hex(6) })).Items);
    }
}
