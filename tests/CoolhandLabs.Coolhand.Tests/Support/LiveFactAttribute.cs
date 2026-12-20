namespace CoolhandLabs.Tests.Support;

/// <summary>
/// A test against a real Coolhand server, skipped unless <c>COOLHAND_LIVE_BASE_URL</c> (and, unless
/// <see cref="NoKey"/>, <c>COOLHAND_LIVE_API_KEY</c>) is set.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LiveFactAttribute : FactAttribute
{
    public const string BaseUrlVariable = "COOLHAND_LIVE_BASE_URL";
    public const string ApiKeyVariable = "COOLHAND_LIVE_API_KEY";

    /// <summary>The test sends no valid key, so it needs only the base URL.</summary>
    public bool NoKey { get; init; }

    // Computed on read: NoKey is set after the constructor runs.
    public override string? Skip
    {
        get
        {
            if (base.Skip is { } explicitSkip) return explicitSkip;
            if (string.IsNullOrWhiteSpace(BaseUrl)) return "set " + BaseUrlVariable + " to run against a live server";
            if (!NoKey && string.IsNullOrWhiteSpace(ApiKey)) return "set " + ApiKeyVariable + " to run against a live server";
            return null;
        }
        set => base.Skip = value;
    }

    public static string? BaseUrl => Environment.GetEnvironmentVariable(BaseUrlVariable);

    public static string? ApiKey => Environment.GetEnvironmentVariable(ApiKeyVariable);
}
