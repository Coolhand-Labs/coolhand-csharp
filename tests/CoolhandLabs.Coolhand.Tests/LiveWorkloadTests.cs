using CoolhandLabs.Tests.Support;

namespace CoolhandLabs.Tests;

/// <summary>Opt-in: runs against a real server when COOLHAND_LIVE_BASE_URL and COOLHAND_LIVE_API_KEY are set. Read-only.</summary>
public class LiveWorkloadTests
{
    private static Coolhand Client() => new(new CoolhandOptions
    {
        ApiKey = Environment.GetEnvironmentVariable(LiveFactAttribute.ApiKeyVariable),
        BaseUrl = Environment.GetEnvironmentVariable(LiveFactAttribute.BaseUrlVariable),
    });

    [LiveFact]
    public async Task ListsAndGetsAWorkloadByHashidAndBySlug()
    {
        await using var coolhand = Client();
        var page = await coolhand.SearchWorkloadsAsync(new Models.SearchWorkloadsParams { Per = 5 });
        Assert.True(page.Items.Count > 0, "the live account needs at least one workload");

        var listed = page.Items[0];
        var id = listed["id"]!.GetValue<string>();
        var byId = await coolhand.GetWorkloadAsync(id);
        Assert.Equal(id, byId["id"]!.GetValue<string>());
        Assert.Equal(listed["slug"]?.GetValue<string>(), byId["slug"]?.GetValue<string>());
        Assert.Equal(listed["url"]?.GetValue<string>(), byId["url"]?.GetValue<string>());

        var slug = byId["slug"]?.GetValue<string>();
        if (slug is not null)
        {
            var bySlug = await coolhand.GetWorkloadAsync(slug.ToUpperInvariant());
            Assert.Equal(id, bySlug["id"]!.GetValue<string>());
        }
    }

    [LiveFact]
    public async Task AnUnknownWorkloadIsA404()
    {
        await using var coolhand = Client();
        var e = await Assert.ThrowsAsync<CoolhandHttpException>(() => coolhand.GetWorkloadAsync("no-such-workload-slug-zzz"));
        Assert.Equal(404, e.StatusCode);
    }
}
