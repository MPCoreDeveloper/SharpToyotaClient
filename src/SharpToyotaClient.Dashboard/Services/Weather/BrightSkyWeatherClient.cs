using System.Globalization;
using System.Net;
using System.Text.Json;

namespace SharpToyotaClient.Dashboard.Services.Weather;

/// <summary>
/// Reads the current air temperature from Bright Sky, the free DWD (German weather service) API.
/// </summary>
/// <remarks>
/// No account or key is required. Coverage is Europe, with the highest resolution over Germany, so it
/// is a good alternative to Open-Meteo for Dutch, Belgian and German users.
/// </remarks>
public sealed class BrightSkyWeatherClient(
    HttpClient httpClient,
    ILogger<BrightSkyWeatherClient>? logger = null,
    string? baseUrl = null) : WeatherClientBase(httpClient, logger)
{
    /// <summary>Public Bright Sky endpoint used when no override is configured.</summary>
    public const string DefaultBaseUrl = "https://api.brightsky.dev/current_weather"; // NOSONAR: public keyless API base URL, overridable

    private readonly string _baseUrl = string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.Trim();

    /// <inheritdoc />
    public override string Name => WeatherProviders.BrightSky;

    /// <inheritdoc />
    protected override Uri BuildRequestUri(double latitude, double longitude)
    {
        var separator = _baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';

        return new Uri(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{_baseUrl}{separator}lat={latitude:0.##}&lon={longitude:0.##}"),
            UriKind.Absolute);
    }

    /// <inheritdoc />
    protected override double ReadTemperature(JsonElement root) =>
        RequireNumber(RequireObject(root, "weather", Name), "temperature", $"{Name}.weather");

    /// <inheritdoc />
    protected override string DescribeFailure(HttpStatusCode status) =>
        status is HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity
            ? $"{status} — Bright Sky is built from German DWD stations, so there is no source near this position. Pick Open-Meteo or MET Norway for worldwide coverage"
            : base.DescribeFailure(status);

    /// <inheritdoc />
    protected override DateTimeOffset ReadObservedUtc(JsonElement root) =>
        root.TryGetProperty("weather", out var weather) &&
        weather.TryGetProperty("timestamp", out var timestamp)
            ? ParseTimestamp(timestamp.GetString())
            : DateTimeOffset.UtcNow;
}
