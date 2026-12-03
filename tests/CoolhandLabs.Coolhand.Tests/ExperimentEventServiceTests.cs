using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using CoolhandLabs.Services;
using CoolhandLabs.Tests.Support;

namespace CoolhandLabs.Tests;

[Collection("global")]
public class ExperimentEventServiceTests
{
    /// <summary>A fake <c>experiment_events</c> endpoint that can hold its first request until released.</summary>
    private sealed class EventsApi : HttpMessageHandler
    {
        private readonly ConcurrentQueue<JsonArray> _batches = new();
        private readonly TaskCompletionSource _firstArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _count;

        public TaskCompletionSource? HoldFirst { get; init; }

        public int MaxBodyBytes { get; init; } = ExperimentEventService.DefaultMaxBatchBytes;

        public string? SeenAmbient { get; private set; }

        public Func<int, JsonArray, HttpResponseMessage> Responder { get; set; } = (_, events) => Accepted(events);

        public IReadOnlyList<JsonArray> Batches => _batches.ToList();

        public IReadOnlyList<string?> Types => Batches.SelectMany(b => b).Select(e => e!["type"]?.GetValue<string>()).ToList();

        public Task FirstArrived => _firstArrived.Task;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("/api/v2/experiment_events", request.RequestUri!.AbsolutePath);
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Assert.True(Encoding.UTF8.GetByteCount(body) <= MaxBodyBytes);
            SeenAmbient = Ambient.Value;
            var events = (JsonArray)JsonNode.Parse(body)!["events"]!;
            _batches.Enqueue(events);
            var n = Interlocked.Increment(ref _count);
            if (n == 1)
            {
                _firstArrived.TrySetResult();
                if (HoldFirst is not null) await HoldFirst.Task;
            }
            return Responder(n, events);
        }

        public static HttpResponseMessage Accepted(JsonArray events) => Respond(Results(events, _ => null));

        /// <summary>One result per event in the batch, rejected with the errors <paramref name="errorsFor"/> gives (null accepts it).</summary>
        public static JsonArray Results(JsonArray events, Func<JsonNode, JsonObject?> errorsFor) =>
            new(events.Select((e, i) =>
            {
                var errors = errorsFor(e!);
                return (JsonNode)new JsonObject
                {
                    ["index"] = i, ["type"] = e!["type"]?.DeepClone(), ["status"] = errors is null ? "accepted" : "rejected", ["errors"] = errors,
                };
            }).ToArray());

        public static HttpResponseMessage Respond(JsonArray results) =>
            FakeHandler.Json(202, new JsonObject { ["results"] = results }.ToJsonString());
    }

    private static readonly AsyncLocal<string?> Ambient = new();

    private static ExperimentEventService Service(HttpMessageHandler api, bool silent = true, bool dryRun = false) =>
        new(new ServiceConfig { ApiKey = "ch_key", BaseUrl = "https://coolhand.test", HttpMessageHandler = api, Silent = silent, DryRun = dryRun })
        {
            RetryDelay = TimeSpan.FromMilliseconds(10),
        };

    private static JsonObject Exposure(int i) => new()
    {
        ["type"] = "experiment.exposure", ["experiment_key"] = "TicketTriage#call/haiku", ["fingerprint"] = "3f9a", ["arm"] = "challenger",
        ["unit_bucket"] = 1742, ["traffic_percent"] = 20.0, ["call_id"] = "call-" + i, ["occurred_at"] = "2026-12-02T00:00:00Z",
    };

    private static JsonObject Registration(string fingerprint = "3f9a") => new()
    {
        ["type"] = "experiment.registered", ["experiment_key"] = "TicketTriage#call/haiku", ["fingerprint"] = fingerprint,
        ["hypothesis"] = new JsonObject { ["text"] = "haiku is enough" }, ["window"] = new JsonObject { ["ends_at"] = "2026-12-21T00:00:00Z" },
        ["traffic_percent"] = 20.0, ["challenger"] = new JsonObject { ["changed"] = new JsonArray("model") }, ["sent_at"] = "2026-12-02T00:00:00Z",
    };

    private static JsonObject Ending(string fingerprint = "3f9a") => new()
    {
        ["type"] = "experiment.ended", ["experiment_key"] = "TicketTriage#call/haiku", ["fingerprint"] = fingerprint,
        ["ended_at"] = "2026-12-21T00:00:00Z",
    };

    private static async Task Flushed(ExperimentEventService service) => Assert.True(await service.FlushAsync(TimeSpan.FromSeconds(10)));

    [Fact]
    public void TargetsTheExperimentEventsEndpoint() =>
        Assert.Equal("https://coolhand.test/api/v2/experiment_events", Service(new EventsApi()).ApiEndpoint);

    [Fact]
    public void ProductionLimitsAre10MBBodiesAnd10000QueuedEvents()
    {
        var service = Service(new EventsApi());
        Assert.Equal(10 * 1024 * 1024 - 1024, service.MaxBatchBytes);
        Assert.Equal(10_000, service.MaxQueuedEvents);
    }

    [Fact]
    public async Task SendsEventsUnchangedAndInOrderWithoutAFlush()
    {
        var api = new EventsApi();
        var service = Service(api);
        var registration = Registration();
        service.Register(registration);
        service.Expose(Exposure(1));
        service.Ended(Ending());
        await api.FirstArrived.WaitAsync(TimeSpan.FromSeconds(10));
        await Flushed(service);
        Assert.Equal(new[] { "experiment.registered", "experiment.exposure", "experiment.ended" }, api.Types);
        Assert.Equal(registration.ToJsonString(), api.Batches[0][0]!.ToJsonString());
    }

    [Fact]
    public async Task SendsWhatWasQueuedNotWhatTheCallerChangedAfterwards()
    {
        var api = new EventsApi();
        var service = Service(api);
        var exposure = Exposure(1);
        service.Expose(exposure);
        exposure["arm"] = "champion";
        await Flushed(service);
        Assert.Equal("challenger", api.Batches.Single()[0]!["arm"]!.GetValue<string>());
    }

    [Fact]
    public async Task SplitsABacklogIntoRequestsOfAtMost500OneAtATime()
    {
        var hold = new TaskCompletionSource();
        var api = new EventsApi { HoldFirst = hold };
        var service = Service(api);
        service.Expose(Exposure(0));
        await api.FirstArrived.WaitAsync(TimeSpan.FromSeconds(10));
        for (var i = 1; i <= 1200; i++) service.Expose(Exposure(i));
        Assert.Single(api.Batches);
        hold.SetResult();
        await Flushed(service);
        Assert.Equal(new[] { 1, 500, 500, 200 }, api.Batches.Select(b => b.Count));
        Assert.Equal(Enumerable.Range(0, 1201).Select(i => "call-" + i),
            api.Batches.SelectMany(b => b).Select(e => e!["call_id"]!.GetValue<string>()));
    }

    [Fact]
    public async Task SendsAtMost50RegistrationsAndEndingsPerRequestHoldingTheRestInOrder()
    {
        var hold = new TaskCompletionSource();
        var api = new EventsApi { HoldFirst = hold };
        var service = Service(api);
        service.Expose(Exposure(0));
        await api.FirstArrived.WaitAsync(TimeSpan.FromSeconds(10));
        for (var i = 0; i < 40; i++) service.Register(Registration(i.ToString("x")));
        for (var i = 0; i < 20; i++) service.Ended(Ending(i.ToString("x")));
        for (var i = 1; i <= 5; i++) service.Expose(Exposure(i));
        hold.SetResult();
        await Flushed(service);
        var second = api.Batches[1];
        Assert.Equal(55, second.Count);
        Assert.Equal(50, second.Count(e => e!["type"]!.GetValue<string>() != "experiment.exposure"));
        var third = api.Batches[2];
        Assert.Equal(10, third.Count);
        Assert.All(third, e => Assert.Equal("experiment.ended", e!["type"]!.GetValue<string>()));
        Assert.Equal("a", third[0]!["fingerprint"]!.GetValue<string>());
    }

    [Fact]
    public async Task KeepsEachRequestUnderTheBodyLimit()
    {
        var hold = new TaskCompletionSource();
        var api = new EventsApi { HoldFirst = hold, MaxBodyBytes = 10_000 };
        var service = Service(api);
        service.MaxBatchBytes = 10_000;
        service.Expose(Exposure(0));
        await api.FirstArrived.WaitAsync(TimeSpan.FromSeconds(10));
        var padding = new string('x', 2_500);
        for (var i = 1; i <= 4; i++)
        {
            var e = Exposure(i);
            e["facts"] = new JsonObject { ["error_message"] = padding };
            service.Expose(e);
        }
        hold.SetResult();
        await Flushed(service);
        Assert.Equal(new[] { 1, 3, 1 }, api.Batches.Select(b => b.Count));
    }

    [Fact]
    public async Task DropsWithAWarningAnEventThatAloneIsOverTheBodyLimit()
    {
        using var logs = new LogCapture();
        var api = new EventsApi();
        var service = Service(api, silent: false);
        service.MaxBatchBytes = 1_000;
        var huge = Exposure(1);
        huge["facts"] = new JsonObject { ["error_message"] = new string('x', 1_000) };
        service.Expose(huge);
        service.Expose(Exposure(2));
        await Flushed(service);
        Assert.Equal("call-2", api.Batches.Single().Single()!["call_id"]!.GetValue<string>());
        Assert.Contains("larger than the 10MB request limit", logs.All);
    }

    [Fact]
    public async Task DropsWithAWarningAnEventOverTheServers128KBEventLimit()
    {
        using var logs = new LogCapture();
        var api = new EventsApi();
        var service = Service(api, silent: false);
        var over = Exposure(1);
        over["facts"] = new JsonObject { ["error_message"] = new string('x', ExperimentEventService.MaxEventBytes) };
        var under = Exposure(2);
        under["facts"] = new JsonObject { ["error_message"] = new string('x', ExperimentEventService.MaxEventBytes - 1_000) };
        service.Expose(over);
        service.Expose(under);
        await Flushed(service);
        Assert.Equal("call-2", api.Batches.Single().Single()!["call_id"]!.GetValue<string>());
        Assert.Contains("larger than the 128KB event limit", logs.All);
    }

    [Fact]
    public async Task KeepsAnEventOver128KBOnlyBecauseOfEscapesTheServerDoesNotWrite()
    {
        using var logs = new LogCapture();
        var api = new EventsApi();
        var service = Service(api, silent: false);
        var emoji = Exposure(1);
        // 12 bytes per emoji as escaped here, 4 as the server measures it: about 240KB sent, 80KB to the server.
        emoji["facts"] = new JsonObject { ["error_message"] = string.Concat(Enumerable.Repeat(char.ConvertFromUtf32(0x1F600), 20_000)) };
        service.Expose(emoji);
        await Flushed(service);
        Assert.Equal("call-1", api.Batches.Single().Single()!["call_id"]!.GetValue<string>());
        Assert.DoesNotContain("event limit", logs.All);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task TheEventLimitIsExactly128KB(int bytesOver, bool kept)
    {
        using var logs = new LogCapture();
        var api = new EventsApi();
        var service = Service(api, silent: false);
        var sized = Exposure(1);
        sized["facts"] = new JsonObject { ["error_message"] = "" };
        var overhead = Encoding.UTF8.GetByteCount(Internal.Json.Stringify(sized));
        sized["facts"]!["error_message"] = new string('x', ExperimentEventService.MaxEventBytes - overhead + bytesOver);
        Assert.Equal(ExperimentEventService.MaxEventBytes + bytesOver, Encoding.UTF8.GetByteCount(Internal.Json.Stringify(sized)));
        service.Expose(sized);
        service.Expose(Exposure(2));
        await Flushed(service);
        Assert.Equal(kept ? new[] { "call-1", "call-2" } : new[] { "call-2" },
            api.Batches.SelectMany(b => b).Select(e => e!["call_id"]!.GetValue<string>()));
        Assert.Equal(!kept, logs.All.Contains("larger than the 128KB event limit", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GivesNoAllowanceForAnEscapedBackslashFollowedByU()
    {
        using var logs = new LogCapture();
        var api = new EventsApi();
        var service = Service(api, silent: false);
        var literal = Exposure(1);
        // The text A, written \\u0041 here and by the server alike: no escape, so nothing to allow for.
        literal["facts"] = new JsonObject { ["error_message"] = string.Concat(Enumerable.Repeat("\\u0041", ExperimentEventService.MaxEventBytes / 7)) };
        service.Expose(literal);
        service.Expose(Exposure(2));
        await Flushed(service);
        Assert.Equal("call-2", api.Batches.Single().Single()!["call_id"]!.GetValue<string>());
        Assert.Contains("larger than the 128KB event limit", logs.All);
    }

    [Fact]
    public async Task KeepsAnEventOver128KBOnlyBecauseOfControlCharactersTheServerStrips()
    {
        using var logs = new LogCapture();
        var api = new EventsApi();
        var service = Service(api, silent: false);
        var controls = Exposure(1);
        // 7000 bytes of \u0001, \b and \f here that the server strips before measuring.
        controls["facts"] = new JsonObject
        {
            ["error_message"] = new string('x', ExperimentEventService.MaxEventBytes - 1_000) + new string((char)1, 1_000)
                + new string((char)8, 250) + new string((char)12, 250),
        };
        service.Expose(controls);
        await Flushed(service);
        Assert.Equal("call-1", api.Batches.Single().Single()!["call_id"]!.GetValue<string>());
        Assert.DoesNotContain("event limit", logs.All);
    }

    [Fact]
    public async Task NeverThrowsIntoTheCaller()
    {
        using var logs = new LogCapture();
        var api = new EventsApi();
        var service = Service(api, silent: false);
        service.Register(Exposure(1));
        service.Expose(null!);
        service.Ended(new JsonObject { ["type"] = 7 });
        var unserializable = Exposure(2);
        unserializable["facts"] = new JsonObject { ["latency_ms"] = double.NaN };
        service.Expose(unserializable);
        service.Expose(Exposure(3));
        await Flushed(service);
        Assert.Equal("call-3", api.Batches.Single().Single()!["call_id"]!.GetValue<string>());
        Assert.Contains("expected type \"experiment.registered\", got \"experiment.exposure\"", logs.All);
        Assert.Contains("got none", logs.All);
        Assert.Contains("got 7", logs.All);
        Assert.Contains("dropped an experiment.exposure event", logs.All);
    }

    [Fact]
    public async Task DropsNewEventsOnceTheQueueIsFullWarningOnceUntilItDrains()
    {
        using var logs = new LogCapture();
        var hold = new TaskCompletionSource();
        var api = new EventsApi { HoldFirst = hold };
        var service = Service(api, silent: false);
        service.MaxQueuedEvents = 20;
        service.Expose(Exposure(0));
        await api.FirstArrived.WaitAsync(TimeSpan.FromSeconds(10));
        for (var i = 1; i <= 25; i++) service.Expose(Exposure(i));
        service.Register(Registration());
        hold.SetResult();
        await Flushed(service);
        Assert.Equal(21, api.Batches.Sum(b => b.Count));
        Assert.Single(logs.Messages, m => m.Message.Contains("queue is full", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WarnsAgainWhenTheQueueFillsUpAfterItHasDrained()
    {
        using var logs = new LogCapture();
        var firstHold = new TaskCompletionSource();
        var secondHold = new TaskCompletionSource();
        var secondArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new EventsApi { HoldFirst = firstHold };
        api.Responder = (n, events) =>
        {
            if (n == 3)
            {
                secondArrived.TrySetResult();
                secondHold.Task.Wait();
            }
            return EventsApi.Accepted(events);
        };
        var service = Service(api, silent: false);
        service.MaxQueuedEvents = 5;
        int FullWarnings() => logs.Messages.Count(m => m.Message.Contains("queue is full", StringComparison.Ordinal));

        service.Expose(Exposure(0));
        await api.FirstArrived.WaitAsync(TimeSpan.FromSeconds(10));
        for (var i = 1; i <= 8; i++) service.Expose(Exposure(i));
        Assert.Equal(1, FullWarnings());
        firstHold.SetResult();
        await Flushed(service);

        service.Expose(Exposure(10));
        await secondArrived.Task.WaitAsync(TimeSpan.FromSeconds(10));
        for (var i = 11; i <= 18; i++) service.Expose(Exposure(i));
        secondHold.SetResult();
        await Flushed(service);
        Assert.Equal(2, FullWarnings());
        Assert.Equal(12, api.Batches.Sum(b => b.Count));
    }

    [Theory]
    [InlineData(503)]
    [InlineData(429)]
    [InlineData(0)]
    public async Task RetriesOnceOnANetworkError429Or5xx(int firstStatus)
    {
        var api = new EventsApi
        {
            Responder = (n, events) => n > 1 ? EventsApi.Accepted(events)
                : firstStatus == 0 ? throw new HttpRequestException("reset") : FakeHandler.Json(firstStatus, "{}"),
        };
        using var logs = new LogCapture();
        var service = Service(api);
        service.Expose(Exposure(1));
        await Flushed(service);
        Assert.Equal(2, api.Batches.Count);
        Assert.Equal(api.Batches[0].ToJsonString(), api.Batches[1].ToJsonString());
        Assert.DoesNotContain("Dropped", logs.All);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(413)]
    [InlineData(422)]
    public async Task DoesNotRetryAnotherClientErrorAndReportsTheDropEvenWhenSilent(int status)
    {
        using var logs = new LogCapture();
        var api = new EventsApi { Responder = (_, _) => FakeHandler.Json(status, "{\"errors\":{\"events\":[\"too many\"]}}") };
        var service = Service(api);
        service.Expose(Exposure(1));
        await Flushed(service);
        Assert.Single(api.Batches);
        Assert.Contains(logs.Messages, m => m.Level == CoolhandLogLevel.Error && m.Message.Contains("Dropped 1 experiment event(s)", StringComparison.Ordinal)
            && m.Message.Contains("(" + status + ")", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DropsTheBatchWithAnErrorWhenTheRetryFailsToo()
    {
        using var logs = new LogCapture();
        var api = new EventsApi { Responder = (_, _) => FakeHandler.Json(500, "{\"error\":\"ch_key boom\"}") };
        var service = Service(api);
        service.Expose(Exposure(1));
        await Flushed(service);
        Assert.Equal(2, api.Batches.Count);
        Assert.Contains(logs.Messages, m => m.Level == CoolhandLogLevel.Error && m.Message.Contains("(500)", StringComparison.Ordinal));
        Assert.DoesNotContain("ch_key", logs.All);
    }

    [Fact]
    public async Task WarnsForEachRejectedEventNamingItAndStaysQuietWhenSilent()
    {
        // Built from the batch actually sent: the drain can start before the later events are queued.
        HttpResponseMessage Rejecting(int n, JsonArray events)
        {
            var results = EventsApi.Results(events, e =>
                e["call_id"]?.GetValue<string>() == "call-2" ? new JsonObject { ["unit_bucket"] = new JsonArray("must be 0-9999") }
                : e["type"]?.GetValue<string>() == "experiment.ended" ? new JsonObject { ["ended_at"] = new JsonArray("is missing") }
                : null);
            results.Add(new JsonObject { ["index"] = 9, ["type"] = null, ["status"] = "rejected", ["errors"] = new JsonObject() });
            return EventsApi.Respond(results);
        }
        using var logs = new LogCapture();
        var loud = Service(new EventsApi { Responder = Rejecting }, silent: false);
        loud.Expose(Exposure(1));
        loud.Expose(Exposure(2));
        loud.Ended(Ending("beef"));
        await Flushed(loud);
        Assert.Contains("experiment.exposure for \"TicketTriage#call/haiku\" (call_id call-2) was rejected: {\"unit_bucket\":[\"must be 0-9999\"]}", logs.All);
        Assert.Contains("experiment.ended for \"TicketTriage#call/haiku\" (fingerprint beef) was rejected", logs.All);
        Assert.Contains("experiment event 9 was rejected", logs.All);
        Assert.DoesNotContain("call-1", logs.All);

        using var quietLogs = new LogCapture();
        var quiet = Service(new EventsApi { Responder = Rejecting });
        quiet.Expose(Exposure(2));
        quiet.Ended(Ending("cafe"));
        await Flushed(quiet);
        Assert.DoesNotContain("was rejected", quietLogs.All);
    }

    [Fact]
    public async Task WarnsWithoutThrowingWhenTheResultsAreUnreadable()
    {
        using var logs = new LogCapture();
        var service = Service(new EventsApi { Responder = (_, _) => FakeHandler.Json(202, "not json") }, silent: false);
        service.Expose(Exposure(1));
        await Flushed(service);
        Assert.Contains("could not read the results", logs.All);
    }

    [Fact]
    public async Task SendsNothingOnADryRun()
    {
        var api = new EventsApi();
        var service = Service(api, dryRun: true);
        service.Expose(Exposure(1));
        await Flushed(service);
        service.Expose(Exposure(2));
        await Flushed(service);
        Assert.Empty(api.Batches);
    }

    [Fact]
    public async Task FlushReturnsAtOnceWithNothingQueuedAndIncludesEventsQueuedWhileABatchIsInFlight()
    {
        var hold = new TaskCompletionSource();
        var api = new EventsApi { HoldFirst = hold };
        var service = Service(api);
        await Flushed(service);
        service.Expose(Exposure(1));
        await api.FirstArrived.WaitAsync(TimeSpan.FromSeconds(10));
        var flush = service.FlushAsync(TimeSpan.FromSeconds(10));
        service.Expose(Exposure(2));
        Assert.False(await service.FlushAsync(TimeSpan.FromMilliseconds(20)));
        hold.SetResult();
        Assert.True(await flush);
        Assert.Equal(2, api.Batches.Sum(b => b.Count));
    }

    [Fact]
    public async Task AnInfiniteFlushWaitsUntilTheQueueDrains()
    {
        var hold = new TaskCompletionSource();
        var api = new EventsApi { HoldFirst = hold };
        var service = Service(api);
        service.Expose(Exposure(1));
        await api.FirstArrived.WaitAsync(TimeSpan.FromSeconds(10));
        var flush = service.FlushAsync(Timeout.InfiniteTimeSpan);
        await Task.Delay(50);
        Assert.False(flush.IsCompleted);
        hold.SetResult();
        Assert.True(await flush.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Single(api.Batches);
    }

    [Fact]
    public async Task FlushThrowsWhenCancelledAndTheQueueGoesOnDraining()
    {
        var hold = new TaskCompletionSource();
        var api = new EventsApi { HoldFirst = hold };
        var service = Service(api);
        service.Expose(Exposure(1));
        await api.FirstArrived.WaitAsync(TimeSpan.FromSeconds(10));
        using var cts = new CancellationTokenSource();
        var flush = service.FlushAsync(TimeSpan.FromSeconds(10), cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => flush);
        hold.SetResult();
        await Flushed(service);
        Assert.Single(api.Batches);
    }

    [Fact]
    public async Task TheDrainDoesNotCarryTheFirstCallersExecutionContext()
    {
        var api = new EventsApi();
        var service = Service(api);
        Ambient.Value = "caller";
        service.Expose(Exposure(1));
        Ambient.Value = null;
        await Flushed(service);
        Assert.Single(api.Batches);
        Assert.Null(api.SeenAmbient);
    }

    [Fact]
    public async Task AFailureEscapingTheDrainEndsItSoFlushReturnsAndTheNextEventRestartsIt()
    {
        using var logs = new LogCapture();
        var api = new EventsApi();
        var service = Service(api);
        var failed = 0;
        service.BeforeTakeBatch = () =>
        {
            if (Interlocked.Exchange(ref failed, 1) == 0) throw new InvalidOperationException("boom");
        };
        service.Expose(Exposure(1));
        var started = DateTime.UtcNow;
        Assert.False(await service.FlushAsync(TimeSpan.FromSeconds(10)));
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
        Assert.Contains(logs.Messages, m => m.Level == CoolhandLogLevel.Error && m.Message.Contains("boom"));
        Assert.Empty(api.Batches);

        service.Expose(Exposure(2));
        await Flushed(service);
        Assert.Equal(2, api.Batches.Single().Count);
    }

    [Fact]
    public async Task CoolhandFlushWaitsForExperimentEventsSentWithTheClientKey()
    {
        var gate = new TaskCompletionSource();
        await using var fake = new FakeCoolhand();
        fake.Api.Gate = gate.Task;
        fake.Api.Responder = (_, _) => FakeHandler.Json(202, "{\"results\":[]}");
        fake.Client.Experiments.Expose(Exposure(1));
        Assert.False(await fake.Client.FlushAsync(TimeSpan.FromMilliseconds(50)));
        gate.SetResult();
        Assert.True(await fake.Client.FlushAsync(TimeSpan.FromSeconds(10)));
        var request = fake.Api.Requests.Single();
        Assert.Equal("/api/v2/experiment_events", request.Uri.AbsolutePath);
        Assert.Equal("ch_test_key", request.Header("X-API-Key"));
    }

    [Fact]
    public async Task CoolhandDisposeWaitsForQueuedExperimentEvents()
    {
        await using var fake = new FakeCoolhand();
        fake.Api.Gate = Task.Delay(200);
        fake.Api.Responder = (_, _) => FakeHandler.Json(202, "{\"results\":[]}");
        fake.Client.Experiments.Expose(Exposure(1));
        fake.Client.Dispose();
        Assert.True(fake.Client.Experiments.IsIdle);
        Assert.Equal("/api/v2/experiment_events", fake.Api.Requests.Single().Uri.AbsolutePath);
    }

    [Fact]
    public async Task CoolhandFlushReturnsFalseWhileAFailedDrainLeavesEventsQueued()
    {
        using var logs = new LogCapture();
        await using var fake = new FakeCoolhand();
        fake.Api.Responder = (_, _) => FakeHandler.Json(202, "{\"results\":[]}");
        var failed = 0;
        fake.Client.Experiments.BeforeTakeBatch = () =>
        {
            if (Interlocked.Exchange(ref failed, 1) == 0) throw new InvalidOperationException("boom");
        };
        fake.Client.Experiments.Expose(Exposure(1));
        Assert.False(await fake.Client.FlushAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(fake.Api.Requests);

        fake.Client.Experiments.Expose(Exposure(2));
        Assert.True(await fake.Client.FlushAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(2, fake.Api.Requests.Single().Json["events"]!.AsArray().Count);
    }
}
