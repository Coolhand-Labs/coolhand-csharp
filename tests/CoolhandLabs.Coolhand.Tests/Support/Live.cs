namespace CoolhandLabs.Tests.Support;

/// <summary>
/// The local Coolhand server the live tests read from: <c>COOLHAND_LIVE_BASE_URL</c> and
/// <c>COOLHAND_LIVE_API_KEY</c> (a private key for that server). Both must be set.
/// </summary>
public static class Live
{
    public static string? BaseUrl => Value("COOLHAND_LIVE_BASE_URL");

    public static string? ApiKey => Value("COOLHAND_LIVE_API_KEY");

    public static bool Configured => BaseUrl is not null && ApiKey is not null;

    private static string? Value(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;
}

/// <summary>A fact that runs only against a live server (see <see cref="Live"/>), and is skipped otherwise.</summary>
public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (!Live.Configured) Skip = "Set COOLHAND_LIVE_BASE_URL and COOLHAND_LIVE_API_KEY to run live tests.";
    }
}
