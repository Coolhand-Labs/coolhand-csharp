namespace CoolhandLabs.Tests.Support;

/// <summary>
/// A fact that runs only against a real server: skipped unless <c>COOLHAND_LIVE_BASE_URL</c> and
/// <c>COOLHAND_LIVE_API_KEY</c> are both set, so <c>dotnet test</c> needs neither.
/// </summary>
public sealed class LiveFactAttribute : FactAttribute
{
    public const string BaseUrlVariable = "COOLHAND_LIVE_BASE_URL";
    public const string ApiKeyVariable = "COOLHAND_LIVE_API_KEY";

    public LiveFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(BaseUrl) || string.IsNullOrWhiteSpace(ApiKey))
        {
            Skip = "Set " + BaseUrlVariable + " and " + ApiKeyVariable + " to run against a live server";
        }
    }

    public static string? BaseUrl => Environment.GetEnvironmentVariable(BaseUrlVariable);

    public static string? ApiKey => Environment.GetEnvironmentVariable(ApiKeyVariable);
}
