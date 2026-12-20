using CoolhandLabs.Services;
using CoolhandLabs.Tests.Support;

namespace CoolhandLabs.Tests;

/// <summary>Read-only proof of <c>GetWorkloadAsync</c> against a live server; skipped without the live variables.</summary>
public class WorkloadLiveTests
{
    private static WorkloadService Service(string? apiKey = null) =>
        new(new ServiceConfig { ApiKey = apiKey ?? LiveFactAttribute.ApiKey, BaseUrl = LiveFactAttribute.BaseUrl });

    [LiveFact]
    public async Task GetWorkloadReturnsTheListedWorkloadWithoutListOnlyFields()
    {
        var listed = (await Service().SearchWorkloadsAsync(new() { Per = 1 })).Items.Single();

        var fetched = await Service().GetWorkloadAsync(listed["id"]!.GetValue<string>());

        Assert.Null(fetched["metrics"]);
        Assert.Null(fetched["templates"]);
        // log_count and last_activity move with live traffic between the two calls, so compare identity and state only.
        foreach (var field in new[]
        {
            "id", "name", "description", "external_key", "reporter", "archived", "system", "merged", "maturity",
            "maturity_override", "archive_suggested", "template_count", "draft_template_count",
        })
        {
            Assert.True(fetched.AsObject().ContainsKey(field), "missing " + field);
            Assert.Equal(listed[field]?.ToJsonString(), fetched[field]?.ToJsonString());
        }
        Assert.True(fetched["log_count"]!.GetValue<long>() >= 0);
    }

    [LiveFact]
    public async Task GetWorkloadRejectsAnUnknownIdWith404()
    {
        var e = await Assert.ThrowsAsync<CoolhandHttpException>(() => Service().GetWorkloadAsync("nosuchid00000"));
        Assert.Equal(404, e.StatusCode);
    }

    [LiveFact]
    public async Task GetWorkloadRejectsAnInvalidKeyWith401()
    {
        var e = await Assert.ThrowsAsync<CoolhandHttpException>(() => Service("ch_priv_definitely_not_a_real_key").GetWorkloadAsync("x"));
        Assert.Equal(401, e.StatusCode);
    }
}
