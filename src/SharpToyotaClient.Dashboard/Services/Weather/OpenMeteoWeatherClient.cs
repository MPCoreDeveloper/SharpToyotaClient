using System.Globalization;
using System.Text.Json;

namespace SharpToyotaClient.Dashboard.Services.Weather;

/// <summary>
/// Reads the current air temperature from Open-Meteo, which needs no API key or registration. This is
/// the default provider.
/// </summary>
/// <remarks>
/// The request asks for <c>current=temperature_2m</c> in UTC, so the response contains a single number
/// and a timestamp. The base URL can be overridden for a self-hosted Open-Meteo or a proxy.
/// </remarks>
public sealed class OpenMeteoWeatherClient(
    HttpClient httpClient,
    ILogger<OpenMeteoWeatherClient>? logger = null,
    string? baseUrl = null) : WeatherClientBase(httpClient, logger)
{
    /// <summary>Public Open-Meteo forecast endpoint used when no override is configured.</summary>
    public const string DefaultBaseUrl = "https://api.open-meteo.com/v1/forecast"; // NOSONAR: public keyless API base URL, overridable

    private readonly string _baseUrl = string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.Trim();

    /// <inheritdoc />
    public override string Name => WeatherProviders.OpenMeteo;

    /// <inheritdoc />
    protected override Uri BuildRequestUri(double latitude, double longitude)
    {
        var separator = _baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';

        return new Uri(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{_baseUrl}{separator}latitude={latitude:0.##}&longitude={longitude:0.##}&current=temperature_2m&timezone=UTC"),
            UriKind.Absolute);
    }

    /// <inheritdoc />
    protected override double ReadTemperature(JsonElement root) =>
        RequireNumber(RequireObject(root, "current", Name), "temperature_2m", $"{Name}.current");

    /// <inheritdoc />
    protected override DateTimeOffset ReadObservedUtc(JsonElement root) =>
        root.TryGetProperty("current", out var current) && current.TryGetProperty("time", out var time)
            ? ParseTimestamp(time.GetString())
            : DateTimeOffset.UtcNow;
}
