using System.Text.Json;
using System.Text.Json.Nodes;
using CoolhandLabs.Internal;
using CoolhandLabs.Models;
using CoolhandLabs.Services;
using CoolhandLabs.Tests.Support;

namespace CoolhandLabs.Tests;

/// <summary>Read-only calls against a live server; skipped unless <see cref="Live"/> is configured.</summary>
public class ExperimentsLiveTests
{
    private static ExperimentService Service(string? apiKey = null) =>
        new(new ServiceConfig { ApiKey = apiKey ?? Live.ApiKey, BaseUrl = Live.BaseUrl });

    [LiveFact]
    public async Task ListsOneExperimentPerPage()
    {
        var page = await Service().ListExperimentsAsync(new ListExperimentsParams { Per = 1 });
        Assert.True(page.Items.Count <= 1);
        Assert.Equal(1, page.Pagination.PerPage);
        Assert.Equal(1, page.Pagination.CurrentPage);
    }

    [LiveFact]
    public async Task GetsAListedExperimentExactlyAsTheServerSendsIt()
    {
        var service = Service();
        var summary = (await service.ListExperimentsAsync(new ListExperimentsParams { Per = 1 })).Items.FirstOrDefault()
                      ?? throw new InvalidOperationException(
                          "The live client has no experiments to read; register one via POST /api/v2/experiments, then rerun.");
        var id = Assert.IsType<string>(summary.Id);

        var detail = await service.GetExperimentAsync(id);

        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, Live.BaseUrl!.TrimEnd('/') + "/api/v2/experiments/" + Uri.EscapeDataString(id));
        request.Headers.Add("X-API-Key", Live.ApiKey);
        using var raw = await http.SendAsync(request);
        Assert.Equal(200, (int)raw.StatusCode);
        JsonAssert.EquivalentIgnoringNulls(JsonNode.Parse(await raw.Content.ReadAsStringAsync()), JsonSerializer.SerializeToNode(detail, ExperimentJsonContext.Default.ExperimentDetail));

        Assert.Equal(summary.Id, detail.Id);
        Assert.Equal(summary.Key, detail.Key);
        Assert.Equal(summary.Arms.Select(a => a.Key), detail.Arms.Select(a => a.Key));
    }

    [LiveFact]
    public async Task AnUnknownIdIs404()
    {
        var e = await Assert.ThrowsAsync<CoolhandHttpException>(() => Service().GetExperimentAsync("nosuchexperiment"));
        Assert.Equal(404, e.StatusCode);
    }

    [LiveFact]
    public async Task AnInvalidKeyIs401OnBothReads()
    {
        var service = Service("ch_definitely_not_a_real_key");
        Assert.Equal(401, (await Assert.ThrowsAsync<CoolhandHttpException>(() => service.ListExperimentsAsync())).StatusCode);
        Assert.Equal(401, (await Assert.ThrowsAsync<CoolhandHttpException>(() => service.GetExperimentAsync("anything"))).StatusCode);
    }

    [LiveFact]
    public async Task AnUnknownStatusFilterIs422()
    {
        var e = await Assert.ThrowsAsync<CoolhandHttpException>(() =>
            Service().ListExperimentsAsync(new ListExperimentsParams { Status = "paused" }));
        Assert.Equal(422, e.StatusCode);
    }
}
