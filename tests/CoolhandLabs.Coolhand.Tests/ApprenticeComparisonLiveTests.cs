using CoolhandLabs.Models;
using CoolhandLabs.Services;
using CoolhandLabs.Tests.Support;

namespace CoolhandLabs.Tests;

/// <summary>
/// End-to-end proof of <c>GetApprenticeComparisonAsync</c> against a real Coolhand server: nothing is faked, and
/// every request is read-only. Skipped unless COOLHAND_LIVE_BASE_URL and COOLHAND_LIVE_API_KEY (a private key) are
/// set. It asserts shape and invariants, never the database's figures.
/// </summary>
public class ApprenticeComparisonLiveTests
{
    private static ApprenticeComparisonService Service(string? key = null) =>
        new(new ServiceConfig { ApiKey = key ?? LiveFactAttribute.ApiKey, BaseUrl = LiveFactAttribute.BaseUrl });

    private static void AssertResponseShape(ApprenticeComparisonResponse result)
    {
        var summary = result.Summary;
        Assert.True(summary.Calls >= 0);
        Assert.True(summary.CallsWithoutAnswerKey >= 0);
        Assert.True(summary.Disagreements >= 0);
        Assert.True(summary.Window.From <= summary.Window.To);
        foreach (var (name, count) in summary.Counts)
        {
            Assert.True(Enum.GetNames<ApprenticeComparisonCategory>()
                .Any(n => System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(n) == name), "unknown category " + name);
            Assert.True(count >= 0);
        }
        Assert.Equal(summary.Comparison.ApprenticeRight + summary.Comparison.ChampionRight, summary.Comparison.Decisive);
        Assert.True(Enum.IsDefined(summary.Comparison.Verdict));
        Assert.True(result.Pagination.TotalCount >= result.Examples.Count);
        Assert.All(result.Examples, e =>
        {
            Assert.False(string.IsNullOrEmpty(e.LogId));
            Assert.False(string.IsNullOrEmpty(e.CallId));
            Assert.True(Enum.IsDefined(e.Category));
        });
    }

    [LiveFact]
    public async Task ReturnsTheSummaryExamplesAndPaginationInTheDocumentedShape() =>
        AssertResponseShape(await Service().GetApprenticeComparisonAsync());

    [LiveFact]
    public async Task ReadsAnEmptyWindowAsARealZeroNotAnError()
    {
        var result = await Service().GetApprenticeComparisonAsync(new ApprenticeComparisonParams
        {
            Since = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Until = new DateTimeOffset(2020, 1, 2, 0, 0, 0, TimeSpan.Zero),
        });
        AssertResponseShape(result);
        Assert.Equal(0, result.Summary.Calls);
        Assert.Equal(ApprenticeComparisonVerdict.InsufficientData, result.Summary.Comparison.Verdict);
        Assert.Empty(result.Examples);
        Assert.Equal(0, result.Pagination.TotalCount);
    }

    [LiveFact]
    public async Task HonoursPerAndFiltersExamplesByCategoryWithoutChangingTheSummary()
    {
        var until = DateTimeOffset.UtcNow;
        var all = await Service().GetApprenticeComparisonAsync(new ApprenticeComparisonParams { Until = until, Per = 1 });
        var filtered = await Service().GetApprenticeComparisonAsync(new ApprenticeComparisonParams
        {
            Until = until, Category = ApprenticeComparisonCategory.BothRight, Per = 1,
        });
        Assert.True(all.Examples.Count <= 1);
        Assert.Equal(1, all.Pagination.PerPage);
        Assert.Equal(all.Summary.Calls, filtered.Summary.Calls);
        Assert.All(filtered.Examples, e => Assert.Equal(ApprenticeComparisonCategory.BothRight, e.Category));
    }

    [LiveFact]
    public async Task AcceptsAnIsoStringBoundWithAnOffset()
    {
        var result = await Service().GetApprenticeComparisonAsync(new ApprenticeComparisonParams
        {
            Since = "2026-12-01T00:00:00+02:00",
            Until = "2026-12-02T00:00:00+02:00",
        });
        AssertResponseShape(result);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 22, 0, 0, TimeSpan.Zero), result.Summary.Window.From.ToUniversalTime());
    }

    [LiveFact]
    public async Task RejectsAnUnknownWorkloadWith422()
    {
        var error = await Assert.ThrowsAsync<CoolhandHttpException>(() =>
            Service().GetApprenticeComparisonAsync(new ApprenticeComparisonParams { WorkloadId = "nosuchworkload" }));
        Assert.Equal(422, error.StatusCode);
    }

    [LiveFact]
    public async Task RejectsAWindowOver180DaysWith422()
    {
        var error = await Assert.ThrowsAsync<CoolhandHttpException>(() =>
            Service().GetApprenticeComparisonAsync(new ApprenticeComparisonParams
            {
                Since = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero),
                Until = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            }));
        Assert.Equal(422, error.StatusCode);
    }

    [LiveFact]
    public async Task RejectsAnInvalidKeyWith401()
    {
        var error = await Assert.ThrowsAsync<CoolhandHttpException>(() =>
            Service("ch_priv_definitely_not_a_real_key").GetApprenticeComparisonAsync());
        Assert.Equal(401, error.StatusCode);
    }

    [LiveFact]
    public async Task IsRejectedByTheServerWith401WhenNoKeyIsSent()
    {
        // The SDK refuses to be built without a key, so the server's own answer is read directly.
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, LiveFactAttribute.BaseUrl!.TrimEnd('/') + "/api/v2/apprentice_comparisons");
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        using var response = await http.SendAsync(request);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
