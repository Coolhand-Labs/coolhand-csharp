using CoolhandLabs.Models;
using CoolhandLabs.Services;
using CoolhandLabs.Tests.Support;

namespace CoolhandLabs.Tests;

/// <summary>Runs against a real server; read-only. See <see cref="LiveFactAttribute"/> for the environment variables.</summary>
public class OptimizationLiveTests
{
    private static OptimizationService Service(string apiKey) =>
        new(new ServiceConfig { ApiKey = apiKey, BaseUrl = LiveFactAttribute.BaseUrl });

    [LiveFact(NoKey = true)]
    public async Task AnInvalidKeyIsRejectedOnBothEndpoints()
    {
        var service = Service("ch_invalid_live_test_key");
        Assert.Equal(401, (await Assert.ThrowsAsync<CoolhandHttpException>(() => service.ListOptimizationsAsync())).StatusCode);
        Assert.Equal(401, (await Assert.ThrowsAsync<CoolhandHttpException>(() => service.GetOptimizationAsync("abc"))).StatusCode);
    }

    [LiveFact(NoKey = true)]
    public async Task NoKeyIsRejectedOnBothEndpoints()
    {
        using var http = new HttpClient { BaseAddress = new Uri(LiveFactAttribute.BaseUrl!) };
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await http.GetAsync("/api/v2/optimizations")).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await http.GetAsync("/api/v2/optimizations/abc")).StatusCode);
    }

    [LiveFact]
    public async Task ListsAndGetsWithTheSuppliedKey()
    {
        var service = Service(LiveFactAttribute.ApiKey!);
        var page = await service.ListOptimizationsAsync(new ListOptimizationsParams { Per = 5 });
        Assert.True(page.Items.Count <= 5);
        Assert.Equal(5, page.Pagination.PerPage);
        foreach (var item in page.Items)
        {
            Assert.False(string.IsNullOrEmpty(item.Id));
            Assert.False(string.IsNullOrEmpty(item.Title));
            Assert.False(string.IsNullOrEmpty(item.CreatedAt));
            // Lifecycle fields are omitted, never null, when they do not apply.
            if (item.Status != "completed")
            {
                Assert.Null(item.CompletionSource);
                Assert.Null(item.CompletedAt);
            }
            if (item.Status != "dismissed") Assert.Null(item.DismissedAt);
        }
        var ex = await Assert.ThrowsAsync<CoolhandHttpException>(() => service.GetOptimizationAsync("does-not-exist"));
        Assert.Equal(404, ex.StatusCode);
        if (page.Items.Count == 0) return;
        var detail = await service.GetOptimizationAsync(page.Items[0].Id);
        Assert.Equal(page.Items[0].Id, detail.Id);
    }
}
