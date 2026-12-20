namespace CoolhandLabs.Tests.Support;

/// <summary>
/// A test against a real Coolhand server, skipped unless <c>COOLHAND_LIVE_BASE_URL</c> and the key variable it
/// names are set. Keys come only from the environment, never from a file in the repo.
/// </summary>
public sealed class LiveFactAttribute : FactAttribute
{
    /// <summary>The server, e.g. <c>http://127.0.0.1:3111</c>.</summary>
    public static string? BaseUrl => Value("COOLHAND_LIVE_BASE_URL");

    /// <summary>The ingest (public) key.</summary>
    public static string? IngestKey => Value("COOLHAND_LIVE_INGEST_KEY");

    /// <summary>The private key.</summary>
    public static string? ApiKey => Value("COOLHAND_LIVE_API_KEY");

    /// <param name="keyVariable"><c>COOLHAND_LIVE_API_KEY</c> (private key, the default) or <c>COOLHAND_LIVE_INGEST_KEY</c>;
    /// null for a test that brings its own (invalid) key.</param>
    public LiveFactAttribute(string? keyVariable = "COOLHAND_LIVE_API_KEY")
    {
        if (BaseUrl is null || (keyVariable is not null && Value(keyVariable) is null))
        {
            Skip = "Live test: set COOLHAND_LIVE_BASE_URL" + (keyVariable is null ? "" : " and " + keyVariable) + " to run it.";
        }
    }

    private static string? Value(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;
}
