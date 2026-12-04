using System.Text.Json.Nodes;
using CoolhandLabs.Internal;
using CoolhandLabs.Tests.Support;

namespace CoolhandLabs.Tests;

[Collection("global")]
public class DeclaredExperimentTests
{
    private static readonly DeclaredContext Tagged = new DeclaredContext().WithExperiment("TicketTriage#call/haiku_is_enough", "challenger", "3f9a1c");

    private static DeclaredContext? Inside(DeclaredContext ctx) => Coolhand.WithContext(ctx, () => Coolhand.CurrentContext);

    [Fact]
    public void DeclaresAnArmWithNoWorkloadOrTemplate() =>
        Assert.Equal("{\"experiment\":{\"key\":\"TicketTriage#call/haiku_is_enough\",\"arm\":\"challenger\",\"fingerprint\":\"3f9a1c\"}}",
            Inside(Tagged)!.ToJson().ToJsonString());

    [Fact]
    public void DeclaresItBesideAWorkloadAndTemplateWithAnOptionalFingerprint()
    {
        var ctx = new DeclaredContext().WithWorkload("w").WithTemplate("t").WithExperiment("exp", "champion");
        Assert.Equal("{\"workload\":{\"key\":\"w\"},\"template\":{\"key\":\"t\"},\"experiment\":{\"key\":\"exp\",\"arm\":\"champion\"}}",
            Inside(ctx)!.ToJson().ToJsonString());
    }

    [Fact]
    public void AcceptsThe255And100CharacterLimitsAndTheWholeAlphabet()
    {
        var key = "A" + new string('z', 254);
        var arm = "0" + new string('_', 99);
        Assert.Equal(new DeclaredExperiment(key, arm), Inside(new DeclaredContext().WithExperiment(key, arm))!.Experiment);
        var punctuated = new DeclaredExperiment("a_.:#/?!-b", "c-d", new string('f', 64));
        Assert.Equal(punctuated, Inside(new DeclaredContext { Experiment = punctuated })!.Experiment);
    }

    [Theory]
    [InlineData("", "arm", null)]
    [InlineData("-lead", "arm", null)]
    [InlineData("has space", "arm", null)]
    [InlineData("café", "arm", null)]
    [InlineData("trailing\n", "arm", null)]
    [InlineData("key", "", null)]
    [InlineData("key", "arm", "")]
    [InlineData("key", "arm", "ABC")]
    [InlineData("key", "arm", "xyz")]
    [InlineData(null, "arm", null)]
    [InlineData("key", null, null)]
    public void DropsAnInvalidTagWithoutThrowingAndStillRunsTheBlock(string? key, string? arm, string? fingerprint)
    {
        using var _ = new LogCapture();
        var ran = Coolhand.WithContext(new DeclaredContext { Experiment = new DeclaredExperiment(key!, arm!, fingerprint) }, () =>
        {
            Assert.Null(Coolhand.CurrentContext);
            return true;
        });
        Assert.True(ran);
    }

    [Fact]
    public void DropsAKeyOrArmOverItsLimit()
    {
        using var _ = new LogCapture();
        Assert.Null(Inside(new DeclaredContext().WithExperiment(new string('a', 256), "arm")));
        Assert.Null(Inside(new DeclaredContext().WithExperiment("key", new string('a', 101))));
        Assert.Null(Inside(new DeclaredContext().WithExperiment("key", "arm", new string('a', 65))));
    }

    [Fact]
    public void WarnsOnlyForTheFirstInvalidTagInAProcess()
    {
        DeclaredContexts.ResetExperimentWarning();
        using var logs = new LogCapture();
        Inside(new DeclaredContext().WithExperiment("bad key", "arm"));
        Inside(new DeclaredContext().WithExperiment("bad key", "arm"));
        Assert.Single(logs.Messages, m => m.Level == CoolhandLogLevel.Warning && m.Message.Contains("experiment ignored", StringComparison.Ordinal));
    }

    [Fact]
    public void AnInnerBlockInheritsTheOuterTagEvenWhenItDeclaresANewWorkload()
    {
        Coolhand.WithContext(Tagged, () =>
        {
            var inner = Inside(new DeclaredContext().WithWorkload("other").WithTemplate("other/t"))!;
            Assert.Equal(Tagged.Experiment, inner.Experiment);
            Assert.Equal(Tagged.Experiment, Inside(new DeclaredContext { Experiment = null, Reporter = "r" })!.Experiment);
        });
    }

    [Fact]
    public void AnInnerTagReplacesTheOuterOneAsAWhole()
    {
        Coolhand.WithContext(Tagged, () =>
            Assert.Equal(new DeclaredExperiment("other", "champion"), Inside(new DeclaredContext().WithExperiment("other", "champion"))!.Experiment));
    }

    [Fact]
    public void AnInvalidInnerTagClearsTheOuterOneRatherThanCountingTowardTheOuterArm()
    {
        using var _ = new LogCapture();
        Coolhand.WithContext(Tagged.WithWorkload("w"), () =>
        {
            var inner = Inside(new DeclaredContext().WithExperiment("bad key", "arm"))!;
            Assert.Null(inner.Experiment);
            Assert.Equal("w", inner.Workload!.Key);
            Assert.Null(Coolhand.WithContext(new DeclaredContext().WithExperiment("bad key", "arm"), () =>
                Coolhand.WithContext(new DeclaredContext { Reporter = "deeper" }, () => Coolhand.CurrentContext))!.Experiment);
        });
    }

    [Fact]
    public async Task SendsDeclaredExperimentOnALogWithNoWorkloadOrTemplate()
    {
        await using var fake = new FakeCoolhand();
        fake.Api.Responder = (_, _) => FakeHandler.Json(201, "{\"id\":\"1\"}");
        await Coolhand.WithContextAsync(Tagged, () => fake.Client.LogRequestAsync(new CallData { Url = "https://api.openai.com/v1/chat/completions" }));
        var log = (JsonObject)fake.Api.Requests.Single().Json["llm_request_log"]!;
        Assert.Equal("{\"experiment\":{\"key\":\"TicketTriage#call/haiku_is_enough\",\"arm\":\"challenger\",\"fingerprint\":\"3f9a1c\"}}",
            log["declared"]!.ToJsonString());
    }

    [Fact]
    public async Task ACapturedCallKeepsTheTagSnapshottedWhenItStarted()
    {
        await using var fake = new FakeCoolhand();
        var provider = new FakeHandler { Responder = (_, _) => FakeHandler.Json(200, "{\"id\":\"chatcmpl\"}") };
        using var http = fake.Http(provider);
        await Coolhand.WithContextAsync(Tagged, () => http.PostAsync("https://api.openai.com/v1/chat/completions", new StringContent("{}")));
        var log = (await fake.WaitForLogsAsync(1)).Single();
        Assert.Equal("challenger", log["declared"]!["experiment"]!["arm"]!.GetValue<string>());
    }
}
