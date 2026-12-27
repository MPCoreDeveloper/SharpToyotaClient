using System.Globalization;
using System.Text.Json;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.Weather;

/// <summary>
/// Reads the current air temperature from OpenWeatherMap. Compared to the keyless providers this one
/// needs a free API key, which is stored encrypted in the database and entered in Settings.
/// </summary>
public sealed class OpenWeatherMapWeatherClient(
    HttpClient httpClient,
    WeatherSettingsProvider settings,
    ILogger<OpenWeatherMapWeatherClient>? logger = null,
    string? baseUrl = null) : WeatherClientBase(httpClient, logger)
{
    /// <summary>Public OpenWeatherMap current-weather endpoint used when no override is configured.</summary>
    public const string DefaultBaseUrl = "https://api.openweathermap.org/data/2.5/weather"; // NOSONAR: public API base URL, overridable

    private readonly string _baseUrl = string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.Trim();
    private string? _resolvedKey;

    /// <inheritdoc />
    public override string Name => WeatherProviders.OpenWeatherMap;

    /// <inheritdoc />
    protected override async ValueTask<Uri> BuildRequestUriAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken)
    {
        _resolvedKey = await settings.GetApiKeyAsync(WeatherProviders.OpenWeatherMap, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(_resolvedKey))
        {
            throw new InvalidOperationException(
                "OpenWeatherMap needs an API key. Add one in Settings → Ambient temperature, or pick a keyless provider.");
        }

        return BuildRequestUri(RoundCoordinate(latitude), RoundCoordinate(longitude));
    }

    /// <inheritdoc />
    protected override Uri BuildRequestUri(double latitude, double longitude)
    {
        var separator = _baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';

        return Build(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{_baseUrl}{separator}lat={latitude:0.##}&lon={longitude:0.##}&units=metric"),
            _resolvedKey);
    }

    /// <summary>Builds the URI for an explicit key; used by the offline tests.</summary>
    /// <param name="latitude">Latitude in degrees.</param>
    /// <param name="longitude">Longitude in degrees.</param>
    /// <param name="apiKey">Key that goes into <c>appid</c>.</param>
    internal Uri BuildRequestUri(double latitude, double longitude, string? apiKey) =>
        Build(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{_baseUrl}{(_baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?')}lat={latitude:0.##}&lon={longitude:0.##}&units=metric"),
            apiKey);

    private static Uri Build(string baseUri, string? apiKey)
    {
        // The key is escaped: a stray '&' or space must not turn into extra query parameters.
        var key = Uri.EscapeDataString(apiKey ?? string.Empty);
        return new Uri($"{baseUri}&appid={key}", UriKind.Absolute);
    }

    /// <inheritdoc />
    protected override double ReadTemperature(JsonElement root) =>
        RequireNumber(RequireObject(root, "main", Name), "temp", $"{Name}.main");

    /// <inheritdoc />
    protected override DateTimeOffset ReadObservedUtc(JsonElement root) =>
        root.TryGetProperty("dt", out var dt) &&
        dt.ValueKind == JsonValueKind.Number &&
        dt.TryGetInt64(out var seconds) &&
        seconds > 0
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : DateTimeOffset.UtcNow;
}
