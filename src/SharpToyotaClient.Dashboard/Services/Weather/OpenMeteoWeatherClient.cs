using System.Globalization;
using System.Text.Json;

namespace SharpToyotaClient.Dashboard.Services.Weather;

/// <summary>
/// Reads the current air temperature from Open-Meteo, which needs no API key or registration.
/// </summary>
/// <remarks>
/// <para>
/// The request asks for <c>current=temperature_2m</c> in UTC, so the response contains a single
/// number and a timestamp. Coordinates are rounded to two decimals (~1 km) before they leave the
/// process: the model is far coarser than that, and it keeps the exact parking spot out of the
/// query string.
/// </para>
/// <para>
/// The public base URL can be overridden with <c>WEATHER_BASE_URL</c> (self-hosted Open-Meteo or a
/// proxy), which is why the default lives in configuration rather than in the call site.
/// </para>
/// </remarks>
public sealed class OpenMeteoWeatherClient : IAmbientWeatherClient, IDisposable
{
    /// <summary>Public Open-Meteo forecast endpoint used when no override is configured.</summary>
    public const string DefaultBaseUrl = "https://api.open-meteo.com/v1/forecast"; // NOSONAR: public keyless API base URL, overridable

    /// <summary>Lowest plausible air temperature in degrees Celsius.</summary>
    internal const double MinPlausibleTempC = -60;

    /// <summary>Highest plausible air temperature in degrees Celsius.</summary>
    internal const double MaxPlausibleTempC = 60;

    private const int CoordinateDecimals = 2;

    private readonly HttpClient _httpClient;
    private readonly ILogger<OpenMeteoWeatherClient>? _logger;
    private readonly string _baseUrl;

    /// <summary>Creates the client.</summary>
    /// <param name="httpClient">HTTP client; the caller owns its lifetime when it passes one in.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="baseUrl">Optional endpoint override.</param>
    public OpenMeteoWeatherClient(
        HttpClient httpClient,
        ILogger<OpenMeteoWeatherClient>? logger = null,
        string? baseUrl = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        _httpClient = httpClient;
        _logger = logger;
        _baseUrl = string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.Trim();
    }

    /// <inheritdoc />
    public string Name => WeatherProviders.OpenMeteo;

    /// <summary>
    /// Builds the request URI. Coordinates are rounded to two decimals and formatted with the
    /// invariant culture, so a Dutch or German server locale cannot turn the decimal point into a
    /// comma and break the query.
    /// </summary>
    internal Uri BuildUri(double latitude, double longitude)
    {
        var lat = Math.Round(latitude, CoordinateDecimals, MidpointRounding.AwayFromZero);
        var lon = Math.Round(longitude, CoordinateDecimals, MidpointRounding.AwayFromZero);
        var separator = _baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';

        return new Uri(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{_baseUrl}{separator}latitude={lat:0.##}&longitude={lon:0.##}&current=temperature_2m&timezone=UTC"),
            UriKind.Absolute);
    }

    /// <inheritdoc />
    public async Task<WeatherObservation> GetCurrentAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient
            .GetAsync(BuildUri(latitude, longitude), cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"Open-Meteo returned {(int)response.StatusCode} ({response.ReasonPhrase}).",
                inner: null,
                statusCode: response.StatusCode);
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var observation = Parse(json);

        _logger?.LogDebug(
            "Open-Meteo reported {TempC} °C at {ObservedUtc} for {Latitude}/{Longitude}",
            observation.TempC,
            observation.ObservedUtc,
            Math.Round(latitude, CoordinateDecimals),
            Math.Round(longitude, CoordinateDecimals));

        return observation;
    }

    /// <summary>Parses an Open-Meteo response body into an observation.</summary>
    /// <param name="json">Raw JSON body.</param>
    /// <exception cref="JsonException">The body is not valid JSON.</exception>
    /// <exception cref="InvalidOperationException">The body has no usable current temperature.</exception>
    internal static WeatherObservation Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (!root.TryGetProperty("current", out var current) ||
            current.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("The weather response has no 'current' object.");
        }

        if (!current.TryGetProperty("temperature_2m", out var temperature) ||
            temperature.ValueKind != JsonValueKind.Number ||
            !temperature.TryGetDouble(out var tempC))
        {
            throw new InvalidOperationException("The weather response has no numeric 'current.temperature_2m'.");
        }

        if (tempC is < MinPlausibleTempC or > MaxPlausibleTempC)
        {
            throw new InvalidOperationException(
                string.Create(CultureInfo.InvariantCulture, $"Implausible air temperature {tempC} °C."));
        }

        var observed = DateTimeOffset.UtcNow;
        if (current.TryGetProperty("time", out var time) &&
            time.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(
                time.GetString(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            observed = parsed;
        }

        return new WeatherObservation(
            Math.Round(tempC, 1, MidpointRounding.AwayFromZero),
            observed,
            WeatherProviders.OpenMeteo);
    }

    /// <inheritdoc />
    public void Dispose() => _httpClient.Dispose();
}
