using System.Text.Json;
using System.Text.Json.Nodes;
using CoolhandLabs.Internal;
using CoolhandLabs.Models;
using CoolhandLabs.Services;
using CoolhandLabs.Tests.Support;

namespace CoolhandLabs.Tests;

public class ExperimentServiceTests
{
    private static ExperimentService Service(FakeHandler api) =>
        new(new ServiceConfig { ApiKey = "ch_key", BaseUrl = "https://coolhand.test", HttpMessageHandler = api });

    private static FakeHandler Answer(string json, int status = 200, params (string, string)[] headers) =>
        new() { Responder = (_, _) => FakeHandler.Json(status, json, headers) };

    // A real evaluated GET /api/v2/experiments/{id} body, produced by the server's evaluator.
    private const string Evaluated = """
        {
          "arms": [
            {"key": "champion", "name": "Sonnet", "role": "champion", "arm_type": "template", "template_id": "3ld1kyvcz94w", "declared": null},
            {"key": "challenger", "name": "Haiku", "role": "challenger", "arm_type": "metadata_tag", "template_id": null,
             "declared": {"experiment": {"key": "TicketTriage#call/haiku_is_enough", "arm": "challenger"}}}
          ],
          "ended_at": null, "evaluate_at": "2026-12-24T14:02:30Z", "evaluated_at": "2026-12-09T14:02:31Z",
          "hypothesis": "Haiku triages as well as Sonnet, for less.", "id": "yepkmpms9kgv",
          "key": "TicketTriage#call/haiku_is_enough", "kind": "custom", "name": "Haiku is enough", "origin": "api",
          "primary_metric": "correctness_pass_rate", "recommended_arm_key": "challenger",
          "result": {
            "window": {"to": "2026-12-09T14:02:31Z", "from": "2026-12-04T14:02:30Z"},
            "metrics": {
              "cost": {
                "champion": {"n": 394, "z": null, "mean": 0.0042, "note": null, "delta": null, "value": 0.0042, "stddev": 0.0011, "p_winner": 0.0, "confidence": null},
                "challenger": {"n": 375, "z": -57.35, "mean": 0.0009, "note": null, "delta": -0.0033, "value": 0.0009, "stddev": 0.0003, "p_winner": 1.0, "confidence": 0.99}
              },
              "latency": {
                "champion": {"n": 394, "z": null, "mean": 1850.0, "note": null, "delta": null, "value": 1850.0, "stddev": 420.0, "p_winner": 0.0, "confidence": null},
                "challenger": {"n": 375, "z": -37.511, "mean": 910.0, "note": null, "delta": -940.0, "value": 910.0, "stddev": 260.0, "p_winner": 1.0, "confidence": 0.99}
              },
              "failures": {
                "champion": {"n": 400, "z": null, "note": null, "delta": null, "value": 0.015, "p_winner": 0.419, "confidence": null, "conversions": 6},
                "challenger": {"n": 380, "z": -0.218, "note": null, "delta": -0.001842, "value": 0.013158, "p_winner": 0.581, "confidence": null, "conversions": 5}
              },
              "feedback": {
                "champion": {"n": 120, "z": null, "note": null, "delta": null, "value": 0.8, "p_winner": 0.6935, "confidence": null, "conversions": 96},
                "challenger": {"n": 110, "z": -0.505, "note": null, "delta": -0.027273, "value": 0.772727, "p_winner": 0.3065, "confidence": null, "conversions": 85}
              },
              "correctness_score": {
                "champion": {"n": 400, "z": null, "mean": 4.4, "note": null, "delta": null, "value": 4.4, "stddev": 0.7, "p_winner": 0.9676, "confidence": null},
                "challenger": {"n": 380, "z": -1.854, "mean": 4.3, "note": null, "delta": -0.1, "value": 4.3, "stddev": 0.8, "p_winner": 0.0324, "confidence": 0.9}
              },
              "correctness_pass_rate": {
                "champion": {"n": 400, "z": null, "note": null, "delta": null, "value": 0.88, "p_winner": 0.7879, "confidence": null, "conversions": 352},
                "challenger": {"n": 380, "z": -0.81, "note": null, "delta": -0.019474, "value": 0.860526, "p_winner": 0.2121, "confidence": null, "conversions": 327}
              }
            }
          },
          "revisions": [],
          "started_at": "2026-12-04T14:02:30Z", "status": "running", "verdict": "equivalent", "workload_id": null
        }
        """;

    private static JsonObject EvaluatedWith(Action<JsonObject> change)
    {
        var body = JsonNode.Parse(Evaluated)!.AsObject();
        change(body);
        return body;
    }

    [Fact]
    public async Task ListSendsFiltersAsSnakeCaseAndReadsPagination()
    {
        var api = Answer("[]", 200, ("X-Page", "2"), ("X-Per-Page", "5"), ("X-Total-Count", "11"), ("X-Total-Pages", "3"));
        var page = await Service(api).ListExperimentsAsync(new ListExperimentsParams
        {
            Status = "running", Origin = "api", Kind = "model", WorkloadId = "wkl_1", Page = 2, Per = 5,
        });
        Assert.Equal("/api/v2/experiments?status=running&origin=api&kind=model&workload_id=wkl_1&page=2&per=5",
            api.Requests[0].Uri.PathAndQuery);
        Assert.Equal("ch_key", api.Requests[0].Header("X-API-Key"));
        Assert.Empty(page.Items);
        Assert.Equal(new Pagination(2, 5, 11, 3, true, true), page.Pagination);
    }

    [Fact]
    public async Task ListWithNoFiltersSendsNoQuery()
    {
        var api = Answer("[]");
        await Service(api).ListExperimentsAsync();
        Assert.Equal("/api/v2/experiments", api.Requests[0].Uri.PathAndQuery);
    }

    [Fact]
    public async Task ListDropsNullRowsAndLeavesThemOutOfTheEstimatedTotals()
    {
        var page = await Service(Answer("""[null, {"id": "x", "status": "running"}]"""))
            .ListExperimentsAsync(new ListExperimentsParams { Per = 2 });
        var only = Assert.Single(page.Items);
        Assert.Equal("x", only.Id);
        Assert.Equal(new Pagination(1, 2, 1, 1, false, false), page.Pagination);
    }

    [Fact]
    public async Task AFullPageWithNoTotalCountHeaderEstimatesANextPage()
    {
        var page = await Service(Answer("""[{"id": "a", "status": "running"}, {"id": "b", "status": "running"}]"""))
            .ListExperimentsAsync(new ListExperimentsParams { Per = 2 });
        Assert.Equal(["a", "b"], page.Items.Select(item => item.Id));
        Assert.Equal(new Pagination(1, 2, 2, 1, true, false), page.Pagination);
    }

    [Fact]
    public async Task ListBindsSummariesAndToleratesValuesTheDefinitionDoesNotList()
    {
        var row = EvaluatedWith(b =>
        {
            b.Remove("result");
            b.Remove("revisions");
            b["kind"] = null;
            b["primary_metric"] = "agreement_rate";
            b["verdict"] = "promote";
            b["assessment"] = new JsonObject { ["goal"] = "cheaper" };
        });
        var page = await Service(Answer(new JsonArray(row).ToJsonString())).ListExperimentsAsync();

        var summary = Assert.Single(page.Items);
        Assert.Equal("yepkmpms9kgv", summary.Id);
        Assert.Null(summary.Kind);
        Assert.Equal("agreement_rate", summary.PrimaryMetric);
        Assert.Equal("promote", summary.Verdict);
        Assert.Equal("cheaper", summary.AdditionalProperties!["assessment"].GetProperty("goal").GetString());
        Assert.Equal(2, summary.Arms.Count);
        Assert.Equal("template", summary.Arms[0].ArmType);
        Assert.Null(summary.Arms[0].Declared);
        Assert.Equal("challenger", summary.Arms[1].Declared!.Experiment!.Arm);
        Assert.Equal("TicketTriage#call/haiku_is_enough", summary.Arms[1].Declared!.Experiment!.Key);
    }

    [Fact]
    public async Task GetParsesTheEvaluatedExampleWithEveryMetricAndItsFamilyFields()
    {
        var api = Answer(Evaluated);
        var detail = await Service(api).GetExperimentAsync("yepkmpms9kgv");

        Assert.Equal("/api/v2/experiments/yepkmpms9kgv", api.Requests[0].Uri.PathAndQuery);
        Assert.Equal("Haiku triages as well as Sonnet, for less.", detail.Hypothesis);
        Assert.Equal("custom", detail.Kind);
        Assert.Equal("equivalent", detail.Verdict);
        Assert.Equal("challenger", detail.RecommendedArmKey);
        Assert.Null(detail.WorkloadId);
        Assert.Null(detail.EndedAt);
        Assert.Empty(detail.Revisions);
        Assert.Null(detail.AdditionalProperties);

        var result = detail.Result;
        Assert.Equal("2026-12-04T14:02:30Z", result.Window!.From);
        Assert.Equal("2026-12-09T14:02:31Z", result.Window.To);
        var metrics = result.Metrics!;
        Assert.Null(metrics.AdditionalProperties);
        foreach (var rate in new[] { metrics.CorrectnessPassRate, metrics.Feedback, metrics.Failures })
        {
            Assert.Equal(new[] { "challenger", "champion" }, rate.Keys.Order());
        }
        foreach (var average in new[] { metrics.CorrectnessScore, metrics.Cost, metrics.Latency })
        {
            Assert.Equal(new[] { "challenger", "champion" }, average.Keys.Order());
        }

        var passChampion = metrics.CorrectnessPassRate["champion"];
        Assert.Equal(400, passChampion.N);
        Assert.Equal(352, passChampion.Conversions);
        Assert.Equal(0.88, passChampion.Value);
        Assert.Null(passChampion.Delta);
        Assert.Null(passChampion.Z);
        Assert.Null(passChampion.Confidence);
        Assert.Null(passChampion.Note);
        Assert.Equal(0.7879, passChampion.PWinner);

        var costChallenger = metrics.Cost["challenger"];
        Assert.Equal(375, costChallenger.N);
        Assert.Equal(0.0009, costChallenger.Mean);
        Assert.Equal(0.0003, costChallenger.Stddev);
        Assert.Equal(-0.0033, costChallenger.Delta);
        Assert.Equal(-57.35, costChallenger.Z);
        Assert.Equal(0.99, costChallenger.Confidence);
        Assert.Equal(1.0, costChallenger.PWinner);

        Assert.Equal(0.9, metrics.CorrectnessScore["challenger"].Confidence);
        Assert.Equal(1850.0, metrics.Latency["champion"].Mean);
        Assert.Equal(5, metrics.Failures["challenger"].Conversions);
        Assert.Equal(85, metrics.Feedback["challenger"].Conversions);
    }

    [Fact]
    public async Task GetRoundTripsTheEvaluatedExample()
    {
        var detail = await Service(Answer(Evaluated)).GetExperimentAsync("yepkmpms9kgv");
        JsonAssert.Equivalent(JsonNode.Parse(Evaluated), JsonSerializer.SerializeToNode(detail, ExperimentJsonContext.Default.ExperimentDetail));
    }

    [Fact]
    public async Task AnEmptyResultReadsAsNotEvaluatedYet()
    {
        var body = EvaluatedWith(b =>
        {
            b["result"] = new JsonObject();
            b["evaluated_at"] = null;
        });
        var detail = await Service(Answer(body.ToJsonString())).GetExperimentAsync("yepkmpms9kgv");

        Assert.Null(detail.Result.Window);
        Assert.Null(detail.Result.Metrics);
        Assert.Null(detail.Result.AdditionalProperties);
        Assert.Null(detail.EvaluatedAt);
        JsonAssert.EquivalentIgnoringNulls(new JsonObject(), JsonSerializer.SerializeToNode(detail.Result, ExperimentJsonContext.Default.ExperimentResult));
    }

    [Fact]
    public async Task OptionalKeysTheServerLeavesOutReadAsTheDocumentedDefaults()
    {
        var row = Assert.Single((await Service(Answer("""[{"id": "minimal"}]""")).ListExperimentsAsync()).Items);
        Assert.Equal("minimal", row.Id);
        Assert.Null(row.Key);
        Assert.Null(row.Kind);
        Assert.Null(row.Hypothesis);
        Assert.Empty(row.Arms);
        Assert.Null(row.AdditionalProperties);

        var detail = await Service(Answer("""{"id": "minimal", "arms": [{"key": "champion"}]}""")).GetExperimentAsync("minimal");
        Assert.Null(detail.Hypothesis);
        Assert.Null(detail.Result.Window);
        Assert.Null(detail.Result.Metrics);
        Assert.Empty(detail.Revisions);
        var arm = Assert.Single(detail.Arms);
        Assert.Equal("champion", arm.Key);
        Assert.Null(arm.Name);
        Assert.Null(arm.Declared);
    }

    [Fact]
    public async Task NullReadsTheSameAsAbsent()
    {
        var detail = await Service(Answer("""
            {"id": "x", "result": null, "arms": null, "revisions": null, "hypothesis": null}
            """)).GetExperimentAsync("x");
        Assert.Equal(new ExperimentResult(), detail.Result);
        Assert.Empty(detail.Arms);
        Assert.Empty(detail.Revisions);
        Assert.Null(detail.Hypothesis);

        var row = Assert.Single((await Service(Answer("""[{"id": "x", "arms": null}]""")).ListExperimentsAsync()).Items);
        Assert.Empty(row.Arms);
    }

    [Fact]
    public async Task NullsInsideRequiredParentsAreNormalised()
    {
        var body = EvaluatedWith(b =>
        {
            b["arms"]!.AsArray().Insert(0, null);
            b["revisions"] = new JsonArray(null, new JsonObject { ["fingerprint"] = "9c8b7a" });
            var result = b["result"]!.AsObject();
            result["window"] = new JsonObject { ["from"] = null };
            var metrics = result["metrics"]!.AsObject();
            metrics["cost"] = null;
            metrics.Remove("latency");
            metrics["feedback"]!["champion"] = null;
        });
        var detail = await Service(Answer(body.ToJsonString())).GetExperimentAsync("x");

        Assert.Equal(new[] { "champion", "challenger" }, detail.Arms.Select(a => a.Key));
        Assert.Equal("9c8b7a", Assert.Single(detail.Revisions).Fingerprint);
        Assert.Null(detail.Result.Window!.From);
        Assert.Null(detail.Result.Window.To);
        var metrics = detail.Result.Metrics!;
        Assert.Empty(metrics.Cost);
        Assert.Empty(metrics.Latency);
        Assert.Equal("challenger", Assert.Single(metrics.Feedback).Key);
    }

    [Fact]
    public async Task ExtrasOnArmsRevisionsAndTheWindowReachTheCaller()
    {
        var body = EvaluatedWith(b =>
        {
            b["arms"]![1]!["weight"] = 0.5;
            b["arms"]![1]!["declared"]!["experiment"]!["revision"] = "9c8b7a";
            b["result"]!["window"]!["timezone"] = "UTC";
            b["revisions"] = JsonNode.Parse("""[{"fingerprint": "9c8b7a", "status": "running", "label": "haiku"}]""");
        });
        var detail = await Service(Answer(body.ToJsonString())).GetExperimentAsync("x");

        Assert.Equal(0.5, detail.Arms[1].AdditionalProperties!["weight"].GetDouble());
        Assert.Equal("9c8b7a", detail.Arms[1].Declared!.Experiment!.AdditionalProperties!["revision"].GetString());
        Assert.Equal("UTC", detail.Result.Window!.AdditionalProperties!["timezone"].GetString());
        Assert.Equal("haiku", Assert.Single(detail.Revisions).AdditionalProperties!["label"].GetString());
        Assert.Null(detail.Arms[0].AdditionalProperties);
        JsonAssert.EquivalentIgnoringNulls(body, JsonSerializer.SerializeToNode(detail, ExperimentJsonContext.Default.ExperimentDetail));
    }

    [Fact]
    public async Task UnknownKeysAtEveryLevelReachTheCaller()
    {
        var body = EvaluatedWith(b =>
        {
            b["kind"] = null;
            b["primary_metric"] = "agreement_rate";
            b["verdict"] = "promote";
            b["assessment"] = new JsonObject { ["opinion"] = "ship it" };
            var result = b["result"]!.AsObject();
            result["checks"] = new JsonArray(new JsonObject { ["name"] = "sample_size", ["passed"] = true });
            var metrics = result["metrics"]!.AsObject();
            metrics["cost"]!["challenger"]!["interval"] = new JsonArray(0.0007, 0.0011);
            metrics["agreement_rate"] = new JsonObject { ["challenger"] = new JsonObject { ["n"] = 50, ["value"] = 0.94 } };
        });
        var detail = await Service(Answer(body.ToJsonString())).GetExperimentAsync("yepkmpms9kgv");

        Assert.Null(detail.Kind);
        Assert.Equal("agreement_rate", detail.PrimaryMetric);
        Assert.Equal("promote", detail.Verdict);
        Assert.Equal("ship it", detail.AdditionalProperties!["assessment"].GetProperty("opinion").GetString());
        Assert.Equal("sample_size", detail.Result.AdditionalProperties!["checks"][0].GetProperty("name").GetString());
        var interval = detail.Result.Metrics!.Cost["challenger"].AdditionalProperties!["interval"];
        Assert.Equal(0.0011, interval[1].GetDouble());
        Assert.Equal(0.94, detail.Result.Metrics.AdditionalProperties!["agreement_rate"].GetProperty("challenger").GetProperty("value").GetDouble());
        JsonAssert.Equivalent(body, JsonSerializer.SerializeToNode(detail, ExperimentJsonContext.Default.ExperimentDetail));
    }

    [Fact]
    public async Task ExtrasAreReadOnlyAndAWithCopyCannotChangeTheOriginal()
    {
        var body = EvaluatedWith(b => b["assessment"] = new JsonObject { ["opinion"] = "ship it" });
        var detail = await Service(Answer(body.ToJsonString())).GetExperimentAsync("x");
        var copy = detail with { Name = "renamed" };

        Assert.True(((ICollection<KeyValuePair<string, JsonElement>>)copy.AdditionalProperties!).IsReadOnly);
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, JsonElement>)copy.AdditionalProperties!).Remove("assessment"));
        Assert.Equal("ship it", detail.AdditionalProperties!["assessment"].GetProperty("opinion").GetString());
        Assert.Equal("ship it", copy.AdditionalProperties!["assessment"].GetProperty("opinion").GetString());
    }

    [Fact]
    public async Task RevisionsAreTyped()
    {
        var body = EvaluatedWith(b => b["revisions"] = JsonNode.Parse("""
            [{"fingerprint": "9c8b7a", "status": "running", "traffic_percent": 12.5, "registered_at": "2026-11-24T19:52:05Z", "ended_at": null}]
            """));
        var revision = Assert.Single((await Service(Answer(body.ToJsonString())).GetExperimentAsync("x")).Revisions);
        Assert.Equal("9c8b7a", revision.Fingerprint);
        Assert.Equal("running", revision.Status);
        Assert.Equal(12.5, revision.TrafficPercent);
        Assert.Equal("2026-11-24T19:52:05Z", revision.RegisteredAt);
        Assert.Null(revision.EndedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("..")]
    public void GetRejectsABlankIdBeforeAnyRequest(string id)
    {
        var api = new FakeHandler();
        var e = Assert.Throws<ArgumentException>(() => { _ = Service(api).GetExperimentAsync(id); });
        Assert.Equal("getExperiment: id must be a non-empty string", e.Message);
        Assert.Empty(api.Requests);
    }

    [Fact]
    public void GetRejectsANullIdBeforeAnyRequest()
    {
        var api = new FakeHandler();
        var e = Assert.Throws<ArgumentException>(() => { _ = Service(api).GetExperimentAsync(null!); });
        Assert.Equal("getExperiment: id must be a non-empty string", e.Message);
        Assert.Empty(api.Requests);
    }

    [Fact]
    public async Task GetEncodesTheId()
    {
        var api = Answer(Evaluated);
        await Service(api).GetExperimentAsync("a/b c");
        Assert.Equal("/api/v2/experiments/a%2Fb%20c", api.Requests[0].Uri.AbsolutePath);
    }

    [Fact]
    public async Task NonSuccessResponsesThrowWithTheirStatus()
    {
        var notFound = Answer("{\"errors\":{\"experiment\":[\"Couldn't locate the Experiment record\"]}}", 404);
        var e404 = await Assert.ThrowsAsync<CoolhandHttpException>(() => Service(notFound).GetExperimentAsync("nope"));
        Assert.Equal(404, e404.StatusCode);
        Assert.Contains("Couldn't locate the Experiment record", e404.Message);

        var unprocessable = Answer("{\"errors\":{\"status\":[\"must be one of: running, concluded, cancelled\"]}}", 422);
        var e422 = await Assert.ThrowsAsync<CoolhandHttpException>(() =>
            Service(unprocessable).ListExperimentsAsync(new ListExperimentsParams { Status = "paused" }));
        Assert.Equal(422, e422.StatusCode);

        var unauthorized = Answer("{\"error\":\"Invalid API key\"}", 401);
        Assert.Equal(401, (await Assert.ThrowsAsync<CoolhandHttpException>(() => Service(unauthorized).ListExperimentsAsync())).StatusCode);
        Assert.Equal(401, (await Assert.ThrowsAsync<CoolhandHttpException>(() => Service(unauthorized).GetExperimentAsync("x"))).StatusCode);
    }

    [Fact]
    public async Task ABodyOfTheWrongShapeThrowsCoolhandException()
    {
        var wrongType = Answer(EvaluatedWith(b => b["result"]!["metrics"]!["cost"]!["champion"]!["n"] = "many").ToJsonString());
        var e = await Assert.ThrowsAsync<CoolhandException>(() => Service(wrongType).GetExperimentAsync("x"));
        Assert.IsNotType<CoolhandHttpException>(e);
        Assert.StartsWith("Experiment response did not match the expected shape: ", e.Message);
        Assert.Contains("$.result.metrics.cost.champion.n", e.Message);
        Assert.IsAssignableFrom<JsonException>(e.InnerException);

        await Assert.ThrowsAsync<CoolhandException>(() => Service(Answer("{\"id\":\"x\"}")).ListExperimentsAsync());
        await Assert.ThrowsAsync<CoolhandException>(() => Service(Answer("[1]")).ListExperimentsAsync());

        var fractionalCount = Answer(EvaluatedWith(b => b["result"]!["metrics"]!["cost"]!["champion"]!["n"] = 1.5).ToJsonString());
        var fractional = await Assert.ThrowsAsync<CoolhandException>(() => Service(fractionalCount).GetExperimentAsync("x"));
        Assert.StartsWith("Experiment response did not match the expected shape", fractional.Message);
    }

    [Fact]
    public async Task GetThrowsCoolhandExceptionForAnArrayBody()
    {
        var e = await Assert.ThrowsAsync<CoolhandException>(() => Service(Answer("[]")).GetExperimentAsync("x"));
        Assert.IsNotType<CoolhandHttpException>(e);
        Assert.StartsWith("Experiment response did not match the expected shape", e.Message);
    }

    [Fact]
    public async Task CallerCancellationPropagatesFromBothReads()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var api = Answer(Evaluated);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service(api).ListExperimentsAsync(ct: cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service(api).GetExperimentAsync("x", cts.Token));
        Assert.Empty(api.Requests);
    }

    [Theory]
    [InlineData("cost", "n")]
    [InlineData("failures", "n")]
    [InlineData("failures", "conversions")]
    public async Task AScoreMissingARequiredCountThrowsInsteadOfReadingZero(string metric, string field)
    {
        var body = EvaluatedWith(b => b["result"]!["metrics"]![metric]!["champion"]!.AsObject().Remove(field));
        var e = await Assert.ThrowsAsync<CoolhandException>(() => Service(Answer(body.ToJsonString())).GetExperimentAsync("x"));
        Assert.StartsWith("Experiment response did not match the expected shape: ", e.Message);
        Assert.Contains(field, e.Message);
    }

    [Fact]
    public async Task OneMalformedRowFailsTheWholePage()
    {
        var good = EvaluatedWith(b => b.Remove("result"));
        var bad = EvaluatedWith(b =>
        {
            b.Remove("result");
            b["id"] = "bad";
            b["arms"] = "two";
        });
        var api = Answer(new JsonArray(null, good.DeepClone(), bad, good.DeepClone()).ToJsonString());
        var e = await Assert.ThrowsAsync<CoolhandException>(() => Service(api).ListExperimentsAsync());
        Assert.IsNotType<CoolhandHttpException>(e);
        Assert.StartsWith("Experiment response did not match the expected shape at [2]: ", e.Message);
        Assert.Contains("$.arms", e.Message);
    }

    [Fact]
    public async Task TheFacadeExposesBothReads()
    {
        await using var fake = new FakeCoolhand();
        fake.Api.Responder = (request, _) => FakeHandler.Json(200, request.RequestUri!.AbsolutePath.EndsWith("/experiments") ? "[]" : Evaluated);
        Assert.Empty((await fake.Client.ListExperimentsAsync()).Items);
        Assert.Equal("yepkmpms9kgv", (await fake.Client.GetExperimentAsync("yepkmpms9kgv")).Id);
    }
}
