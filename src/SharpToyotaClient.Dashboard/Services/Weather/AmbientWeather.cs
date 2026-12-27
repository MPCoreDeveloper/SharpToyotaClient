namespace SharpToyotaClient.Dashboard.Services.Weather;

/// <summary>
/// Canonical names of the supported ambient-temperature providers and the parsing rules for the
/// configured value.
/// </summary>
/// <remarks>
/// The providers are deliberately keyless where possible: Open-Meteo needs no registration or API
/// key, so a fresh install can fill the temperature buckets without any extra account.
/// </remarks>
public static class WeatherProviders
{
    /// <summary>No external provider; temperatures only arrive through MQTT or the JSON API.</summary>
    public const string Off = "off";

    /// <summary>Open-Meteo (<c>https://open-meteo.com</c>): free, no API key, no registration.</summary>
    public const string OpenMeteo = "open-meteo";

    private static readonly string[] OffAliases = ["off", "none", "disabled", "false", "no", "0"];

    private static readonly string[] OpenMeteoAliases =
        ["open-meteo", "openmeteo", "open-meteo.com", "openmeteo.com"];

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

        return OpenMeteoAliases.Contains(normalized) ? OpenMeteo : null;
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
        return OffAliases.Contains(normalized) || OpenMeteoAliases.Contains(normalized);
    }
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
