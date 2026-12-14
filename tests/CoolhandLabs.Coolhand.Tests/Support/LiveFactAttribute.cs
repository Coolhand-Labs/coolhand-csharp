namespace CoolhandLabs.Tests.Support;

/// <summary>
/// A <see cref="FactAttribute"/> that skips itself unless <c>COOLHAND_LIVE_BASE_URL</c> and
/// <c>COOLHAND_LIVE_API_KEY</c> are both set, so <c>dotnet test</c> never touches the network by default.
/// </summary>
public sealed class LiveFactAttribute : FactAttribute
{
    public const string BaseUrlVariable = "COOLHAND_LIVE_BASE_URL";
    public const string ApiKeyVariable = "COOLHAND_LIVE_API_KEY";

    public LiveFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(BaseUrlVariable))
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ApiKeyVariable)))
        {
            Skip = "Set " + BaseUrlVariable + " and " + ApiKeyVariable + " to run against a live Coolhand server.";
        }
    }
}
