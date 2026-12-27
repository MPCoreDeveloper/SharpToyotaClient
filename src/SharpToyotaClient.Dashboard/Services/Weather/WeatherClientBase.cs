using System.Globalization;
using System.Net;
using System.Text.Json;

namespace SharpToyotaClient.Dashboard.Services.Weather;

/// <summary>
/// Shared request/parse plumbing for the ambient-temperature providers: coordinate rounding, the HTTP
/// call, status handling, plausibility checks and the observation timestamp.
/// </summary>
/// <remarks>
/// A provider only has to build its URI, say where the temperature lives in the JSON and (optionally)
/// add a header. Coordinates are rounded to two decimals (~1 km) before they leave the process: the
/// models are far coarser than that, and it keeps the exact parking spot out of the query string.
/// </remarks>
public abstract class WeatherClientBase : IAmbientWeatherClient, IDisposable
{
    /// <summary>Lowest plausible air temperature in degrees Celsius.</summary>
    internal const double MinPlausibleTempC = -60;

    /// <summary>Highest plausible air temperature in degrees Celsius.</summary>
    internal const double MaxPlausibleTempC = 60;

    /// <summary>Decimals kept when a coordinate is sent to the provider (~1 km).</summary>
    internal const int CoordinateDecimals = 2;

    private readonly HttpClient _httpClient;
    private readonly ILogger? _logger;

    /// <summary>Creates the client.</summary>
    /// <param name="httpClient">HTTP client; this instance owns and disposes it.</param>
    /// <param name="logger">Optional logger.</param>
    protected WeatherClientBase(HttpClient httpClient, ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        _httpClient = httpClient;
        _logger = logger;
    }

    /// <inheritdoc />
    public abstract string Name { get; }

    /// <inheritdoc />
    public async Task<WeatherObservation> GetCurrentAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, await BuildRequestUriAsync(latitude, longitude, cancellationToken).ConfigureAwait(false));
        await ConfigureRequestAsync(request, cancellationToken).ConfigureAwait(false);

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"{Name} returned {DescribeFailure(response.StatusCode)}.",
                inner: null,
                statusCode: response.StatusCode);
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var observation = Parse(json);

        _logger?.LogDebug(
            "{Provider} reported {TempC} °C at {ObservedUtc} for {Latitude}/{Longitude}",
            Name,
            observation.TempC,
            observation.ObservedUtc,
            RoundCoordinate(latitude),
            RoundCoordinate(longitude));

        return observation;
    }

    /// <summary>Builds the request URI with rounded coordinates; visible to the offline tests.</summary>
    internal Uri BuildUri(double latitude, double longitude) =>
        BuildRequestUri(RoundCoordinate(latitude), RoundCoordinate(longitude));

    /// <summary>
    /// Builds the request URI asynchronously, so a provider that needs a stored credential (an API key
    /// read from the encrypted database) can resolve it first.
    /// </summary>
    /// <param name="latitude">Latitude in degrees.</param>
    /// <param name="longitude">Longitude in degrees.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    protected virtual ValueTask<Uri> BuildRequestUriAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult(BuildRequestUri(RoundCoordinate(latitude), RoundCoordinate(longitude)));

    /// <summary>Provider-specific URI, using the already-rounded coordinates.</summary>
    protected abstract Uri BuildRequestUri(double latitude, double longitude);

    /// <summary>Reads the air temperature from the provider's JSON document.</summary>
    /// <exception cref="InvalidOperationException">The temperature is absent or not a number.</exception>
    protected abstract double ReadTemperature(JsonElement root);

    /// <summary>Reads the observation timestamp; defaults to "now" when the provider omits one.</summary>
    protected virtual DateTimeOffset ReadObservedUtc(JsonElement root) => DateTimeOffset.UtcNow;

    /// <summary>Hook for providers that require extra headers.</summary>
    protected virtual void ConfigureRequest(HttpRequestMessage request)
    {
        // Most providers need nothing extra.
    }

    /// <summary>
    /// Asynchronous hook for providers whose headers depend on a stored credential (an API key read
    /// from the encrypted database). Defaults to <see cref="ConfigureRequest"/>.
    /// </summary>
    /// <param name="request">Request that is about to be sent.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    protected virtual ValueTask ConfigureRequestAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ConfigureRequest(request);
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Explains a failed status in the provider's own terms, so the log says "outside coverage"
    /// instead of a bare 404.
    /// </summary>
    /// <param name="status">Status code returned by the provider.</param>
    protected virtual string DescribeFailure(HttpStatusCode status) =>
        $"{(int)status} ({status})";

    /// <summary>Parses a response body into an observation and validates the value.</summary>
    /// <param name="json">Raw JSON body.</param>
    /// <exception cref="JsonException">The body is not valid JSON.</exception>
    /// <exception cref="InvalidOperationException">The body has no plausible temperature.</exception>
    internal WeatherObservation Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var tempC = ReadTemperature(root);

        if (tempC is < MinPlausibleTempC or > MaxPlausibleTempC)
        {
            throw new InvalidOperationException(
                string.Create(CultureInfo.InvariantCulture, $"{Name} reported an implausible {tempC} °C."));
        }

        return new WeatherObservation(
            Math.Round(tempC, 1, MidpointRounding.AwayFromZero),
            ReadObservedUtc(root),
            Name);
    }

    /// <summary>Returns a required object property or throws a descriptive error.</summary>
    /// <param name="parent">Element that should contain the property.</param>
    /// <param name="property">Property name.</param>
    /// <param name="context">Path shown in the exception message.</param>
    internal static JsonElement RequireObject(JsonElement parent, string property, string context)
    {
        if (!parent.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException($"{context}: '{property}' is missing or not an object.");
        }

        return value;
    }

    /// <summary>Returns a required numeric property or throws a descriptive error.</summary>
    /// <param name="parent">Element that should contain the property.</param>
    /// <param name="property">Property name.</param>
    /// <param name="context">Path shown in the exception message.</param>
    internal static double RequireNumber(JsonElement parent, string property, string context)
    {
        if (!parent.TryGetProperty(property, out var value) ||
            value.ValueKind != JsonValueKind.Number ||
            !value.TryGetDouble(out var number))
        {
            throw new InvalidOperationException($"{context}: '{property}' is missing or not numeric.");
        }

        return number;
    }

    /// <summary>Parses an ISO-8601 timestamp, falling back to "now" when it is absent or malformed.</summary>
    /// <param name="value">Raw timestamp.</param>
    internal static DateTimeOffset ParseTimestamp(string? value) =>
        DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : DateTimeOffset.UtcNow;

    /// <summary>Rounds a coordinate to <see cref="CoordinateDecimals"/> decimals.</summary>
    /// <param name="value">Coordinate in degrees.</param>
    internal static double RoundCoordinate(double value) =>
        Math.Round(value, CoordinateDecimals, MidpointRounding.AwayFromZero);

    /// <inheritdoc />
    public void Dispose() => _httpClient.Dispose();
}
