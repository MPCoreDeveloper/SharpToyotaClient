namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>Metadata for one routing provider.</summary>
/// <param name="Key">Value of <c>PLANNING_PROVIDER</c>.</param>
/// <param name="DisplayName">Label shown in the UI.</param>
/// <param name="RequiresApiKey">True when the provider rejects requests without a key.</param>
/// <param name="DefaultProfile">Profile used when none is configured.</param>
/// <param name="DocsUrl">Where to obtain a key or read the terms.</param>
public sealed record PlanningProviderInfo(
    string Key,
    string DisplayName,
    bool RequiresApiKey,
    string DefaultProfile,
    string DocsUrl);

/// <summary>Canonical names of the routing providers and the rules for parsing the configuration.</summary>
/// <remarks>
/// BRouter is the default because it needs no registration and returns elevation and per-way speed
/// limits; OpenRouteService is offered for people who already have a key. Both can be pointed at a
/// self-hosted instance with <see cref="PlanningOptions.BaseUrl"/>.
/// </remarks>
public static class PlanningProviders
{
    /// <summary>The planner is disabled.</summary>
    public const string Off = "off";

    /// <summary>BRouter (<c>https://brouter.de</c>): keyless, elevation, per-way tags. The default.</summary>
    public const string BRouter = "brouter";

    /// <summary>OpenRouteService: hosted, needs a free API key.</summary>
    public const string OpenRouteService = "openrouteservice";

    /// <summary>Every provider, in the order the documentation lists them.</summary>
    public static IReadOnlyList<PlanningProviderInfo> All { get; } =
    [
        new(BRouter, "BRouter", false, "car-eco", "https://brouter.de/brouter/"),
        new(OpenRouteService, "OpenRouteService", true, "driving-car", "https://openrouteservice.org/"),
    ];

    private static readonly string[] OffAliases = ["off", "none", "disabled", "false", "no", "0"];

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["brouter"] = BRouter,
        ["br"] = BRouter,
        ["brouter.de"] = BRouter,
        ["openrouteservice"] = OpenRouteService,
        ["open-route-service"] = OpenRouteService,
        ["ors"] = OpenRouteService,
        ["openrouteservice.org"] = OpenRouteService,
    };

    /// <summary>
    /// Maps a configured provider name to its canonical key, or <see langword="null"/> when the planner
    /// must stay disabled (off, empty or unknown).
    /// </summary>
    /// <param name="provider">Raw value from configuration or an add-on option.</param>
    public static string? Normalize(string? provider)
    {
        if (string.IsNullOrWhiteSpace(provider))
        {
            return null;
        }

        var normalized = provider.Trim().ToLowerInvariant().Replace('_', '-');
        if (OffAliases.Contains(normalized))
        {
            return null;
        }

        return Aliases.TryGetValue(normalized, out var canonical) ? canonical : null;
    }

    /// <summary>True when the value is understood, including the explicit "off" values.</summary>
    /// <param name="provider">Raw configured value.</param>
    public static bool IsKnown(string? provider)
    {
        if (string.IsNullOrWhiteSpace(provider))
        {
            return true;
        }

        var normalized = provider.Trim().ToLowerInvariant().Replace('_', '-');
        return OffAliases.Contains(normalized) || Aliases.ContainsKey(normalized);
    }

    /// <summary>Metadata for a canonical key, or <see langword="null"/> for <c>off</c>/unknown values.</summary>
    /// <param name="provider">Raw configured value.</param>
    public static PlanningProviderInfo? Find(string? provider) =>
        Normalize(provider) is { } canonical
            ? All.FirstOrDefault(info => info.Key == canonical)
            : null;

    /// <summary>True when the provider cannot work without an API key.</summary>
    /// <param name="provider">Raw configured value.</param>
    public static bool RequiresApiKey(string? provider) => Find(provider)?.RequiresApiKey == true;
}
