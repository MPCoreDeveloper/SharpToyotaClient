namespace SharpToyotaClient.Dashboard.Services.Weather;

/// <summary>
/// Metadata for one ambient-temperature provider: the configuration key, how it is shown in the
/// Settings screen and whether it needs an API key.
/// </summary>
/// <param name="Key">Value stored in <c>weather.provider</c> and accepted by <c>WEATHER_PROVIDER</c>.</param>
/// <param name="DisplayName">English label; the UI translates the description by key.</param>
/// <param name="RequiresApiKey">True when the provider rejects requests without a stored key.</param>
/// <param name="DocsUrl">Where to obtain a key or read the terms.</param>
public sealed record WeatherProviderInfo(
    string Key,
    string DisplayName,
    bool RequiresApiKey,
    string DocsUrl);

/// <summary>
/// Canonical names of the supported ambient-temperature providers, their aliases and the rules for
/// parsing the configured value.
/// </summary>
/// <remarks>
/// Three of the four providers need no registration at all (Open-Meteo, Bright Sky and MET Norway),
/// so a fresh install can fill the temperature buckets without any account. OpenWeatherMap is offered
/// for people who already have a key.
/// </remarks>
public static class WeatherProviders
{
    /// <summary>No external provider; temperatures only arrive through MQTT or the JSON API.</summary>
    public const string Off = "off";

    /// <summary>Open-Meteo (<c>https://open-meteo.com</c>): global, free, no API key. The default.</summary>
    public const string OpenMeteo = "open-meteo";

    /// <summary>Bright Sky (<c>https://brightsky.dev</c>): DWD data for Europe, free, no API key.</summary>
    public const string BrightSky = "brightsky";

    /// <summary>MET Norway (<c>https://api.met.no</c>): global, free, no API key, needs a User-Agent.</summary>
    public const string MetNo = "met-no";

    /// <summary>KNMI (<c>https://dataplatform.knmi.nl</c>): Dutch 10-minute stations, free API key.</summary>
    public const string Knmi = "knmi";

    /// <summary>OpenWeatherMap: global, free tier, requires an API key.</summary>
    public const string OpenWeatherMap = "openweathermap";

    /// <summary>Every provider, in the order the Settings screen lists them.</summary>
    public static IReadOnlyList<WeatherProviderInfo> All { get; } =
    [
        new(OpenMeteo, "Open-Meteo", false, "https://open-meteo.com/en/docs"),
        new(Knmi, "KNMI (Netherlands)", true, "https://developer.dataplatform.knmi.nl/edr-api"),
        new(BrightSky, "Bright Sky (DWD, Germany)", false, "https://brightsky.dev/docs/"),
        new(MetNo, "MET Norway", false, "https://api.met.no/doc/TermsOfService"),
        new(OpenWeatherMap, "OpenWeatherMap", true, "https://home.openweathermap.org/api_keys"),
    ];

    private static readonly string[] OffAliases = ["off", "none", "disabled", "false", "no", "0"];

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["open-meteo"] = OpenMeteo,
        ["openmeteo"] = OpenMeteo,
        ["open-meteo.com"] = OpenMeteo,
        ["openmeteo.com"] = OpenMeteo,
        ["brightsky"] = BrightSky,
        ["bright-sky"] = BrightSky,
        ["brightsky.dev"] = BrightSky,
        ["met-no"] = MetNo,
        ["metno"] = MetNo,
        ["met.no"] = MetNo,
        ["knmi"] = Knmi,
        ["knmi.nl"] = Knmi,
        ["dataplatform.knmi.nl"] = Knmi,
        ["openweathermap"] = OpenWeatherMap,
        ["openweather"] = OpenWeatherMap,
        ["owm"] = OpenWeatherMap,
    };

    /// <summary>
    /// Maps a configured provider name to its canonical key, or <see langword="null"/> when the probe
    /// must stay idle (disabled, unknown or empty).
    /// </summary>
    /// <param name="provider">Raw value from configuration, an environment variable or an add-on option.</param>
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

    /// <summary>
    /// True when the value is understood, including the explicit "off" values. Used to warn about a
    /// typo instead of silently disabling the probe.
    /// </summary>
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
    public static WeatherProviderInfo? Find(string? provider) =>
        Normalize(provider) is { } canonical
            ? All.FirstOrDefault(info => info.Key == canonical)
            : null;

    /// <summary>True when the provider cannot work without a stored API key.</summary>
    public static bool RequiresApiKey(string? provider) => Find(provider)?.RequiresApiKey == true;
}


/// <summary>One temperature observation from an external weather service.</summary>
/// <param name="TempC">Air temperature in degrees Celsius.</param>
/// <param name="ObservedUtc">Observation timestamp reported by the service.</param>
/// <param name="Source">Provider key, e.g. <see cref="WeatherProviders.OpenMeteo"/>.</param>
public sealed record WeatherObservation(double TempC, DateTimeOffset ObservedUtc, string Source);

/// <summary>A source of current ambient temperature for a geographic position.</summary>
public interface IAmbientWeatherClient
{
    /// <summary>Canonical provider key, matching <see cref="WeatherProviders"/>.</summary>
    string Name { get; }

    /// <summary>Fetches the current air temperature; throws when the service cannot be used.</summary>
    /// <param name="latitude">Latitude in degrees (already rounded by the caller for privacy).</param>
    /// <param name="longitude">Longitude in degrees (already rounded by the caller for privacy).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<WeatherObservation> GetCurrentAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default);
}
