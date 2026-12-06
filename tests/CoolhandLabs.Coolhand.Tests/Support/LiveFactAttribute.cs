namespace CoolhandLabs.Tests.Support;

/// <summary>
/// A test against a real Coolhand server. Skipped unless <c>COOLHAND_LIVE_BASE_URL</c> and
/// <c>COOLHAND_LIVE_API_KEY</c> are both set, so <c>dotnet test</c> never touches the network by default.
/// </summary>
public sealed class LiveFactAttribute : FactAttribute
{
    public const string BaseUrlVariable = "COOLHAND_LIVE_BASE_URL";
    public const string ApiKeyVariable = "COOLHAND_LIVE_API_KEY";

    public LiveFactAttribute()
    {
        if (BaseUrl is null || ApiKey is null)
        {
            Skip = "Set " + BaseUrlVariable + " and " + ApiKeyVariable + " to run against a live server.";
        }
    }

    public static string? BaseUrl => Read(BaseUrlVariable);

    public static string? ApiKey => Read(ApiKeyVariable);

    private static string? Read(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
