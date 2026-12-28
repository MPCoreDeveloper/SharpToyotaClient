using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>A source of forecast conditions along a route.</summary>
public interface IRouteWeatherSource
{
    /// <summary>False when the source is not configured; the plan then reports weather as unavailable.</summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Fills temperature and wind for the given sample points and their expected passing times.
    /// </summary>
    /// <param name="samples">Points with distance and ETA; the returned list matches them in order.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<RouteWeatherSample>> GetAlongAsync(
        IReadOnlyList<RouteWeatherSample> samples,
        CancellationToken cancellationToken = default);
}

/// <summary>One hourly series returned by the forecast service for one position.</summary>
/// <param name="Times">Hourly timestamps (UTC).</param>
/// <param name="TemperatureC">Temperature per hour.</param>
/// <param name="WindSpeedKmh">Wind speed per hour.</param>
/// <param name="WindFromDeg">Direction the wind comes from, per hour.</param>
internal sealed record HourlyForecast(
    IReadOnlyList<DateTimeOffset> Times,
    IReadOnlyList<double?> TemperatureC,
    IReadOnlyList<double?> WindSpeedKmh,
    IReadOnlyList<double?> WindFromDeg);

/// <summary>
/// Open-Meteo hourly forecast along a route: one request for all sample points, keyless for
/// non-commercial use, the same host the ambient-temperature probe already uses.
/// </summary>
public sealed class OpenMeteoRouteWeather(
    HttpClient httpClient,
    IOptions<PlanningOptions> options,
    ILogger<OpenMeteoRouteWeather>? logger = null) : IRouteWeatherSource
{
    /// <summary>Host used when <see cref="PlanningOptions.WeatherBaseUrl"/> is empty.</summary>
    internal const string DefaultBaseUrl = "https://api.open-meteo.com";

    /// <summary>Coordinates are rounded to this many decimals (~1 km) before they leave the process.</summary>
    internal const int CoordinateDecimals = 2;

    /// <summary>Largest distance between a sample and a forecast hour that is still accepted.</summary>
    private static readonly TimeSpan MaxHourOffset = TimeSpan.FromHours(3);

    private readonly HttpClient _httpClient = httpClient;
    private readonly PlanningOptions _options = options.Value;

    /// <inheritdoc />
    public bool IsAvailable => true;

    /// <inheritdoc />
    public async Task<IReadOnlyList<RouteWeatherSample>> GetAlongAsync(
        IReadOnlyList<RouteWeatherSample> samples,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(samples);

        if (samples.Count == 0)
        {
            return [];
        }

        var points = samples
            .Select(sample => new GeoPoint(
                Round(sample.Point.Latitude),
                Round(sample.Point.Longitude)))
            .ToList();

        using var request = new HttpRequestMessage(HttpMethod.Get, BuildUri(points));
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"Open-Meteo returned {(int)response.StatusCode} for the route forecast.",
                inner: null,
                statusCode: response.StatusCode);
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var forecasts = Parse(body);

        var result = new List<RouteWeatherSample>(samples.Count);
        for (var index = 0; index < samples.Count; index++)
        {
            var sample = samples[index];
            var forecast = index < forecasts.Count ? forecasts[index] : null;
            var hour = forecast is null ? null : NearestHour(forecast, sample.EtaUtc);

            result.Add(sample with
            {
                Point = index < points.Count ? points[index] : sample.Point,
                TemperatureC = hour?.TemperatureC,
                WindSpeedKmh = hour?.WindSpeedKmh,
                WindFromDeg = hour?.WindFromDeg,
            });
        }

        logger?.LogDebug("Route forecast fetched for {Count} points", result.Count);
        return result;
    }

    /// <summary>Builds the forecast URI; visible to the offline tests.</summary>
    /// <param name="points">Already rounded positions.</param>
    internal Uri BuildUri(IReadOnlyList<GeoPoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);

        var latitudes = string.Join(
            ",",
            points.Select(point => point.Latitude.ToString("0.##", CultureInfo.InvariantCulture)));
        var longitudes = string.Join(
            ",",
            points.Select(point => point.Longitude.ToString("0.##", CultureInfo.InvariantCulture)));
        var baseUrl = string.IsNullOrWhiteSpace(_options.WeatherBaseUrl)
            ? DefaultBaseUrl
            : _options.WeatherBaseUrl.TrimEnd('/');

        var days = Math.Clamp(_options.WeatherHorizonDays, 1, 16);
        var request = $"{baseUrl}/v1/forecast?latitude={latitudes}&longitude={longitudes}" +
                      "&hourly=temperature_2m,wind_speed_10m,wind_direction_10m" +
                      $"&wind_speed_unit=kmh&timezone=UTC&forecast_days={days}";

        return new Uri(request);
    }

    /// <summary>Parses one or more location blocks; visible to the offline tests.</summary>
    /// <param name="json">Response body.</param>
    internal static IReadOnlyList<HourlyForecast> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var blocks = root.ValueKind == JsonValueKind.Array
            ? root.EnumerateArray().ToList()
            : [root];

        var forecasts = new List<HourlyForecast>(blocks.Count);
        foreach (var block in blocks)
        {
            forecasts.Add(ParseBlock(block));
        }

        return forecasts;
    }

    /// <summary>Rounds a coordinate before it is sent to the forecast service.</summary>
    /// <param name="value">Coordinate in degrees.</param>
    internal static double Round(double value) =>
        Math.Round(value, CoordinateDecimals, MidpointRounding.AwayFromZero);

    private static HourlyForecast ParseBlock(JsonElement block)
    {
        if (!block.TryGetProperty("hourly", out var hourly))
        {
            return new HourlyForecast([], [], [], []);
        }

        var times = new List<DateTimeOffset>();
        if (hourly.TryGetProperty("time", out var timeValues) && timeValues.ValueKind == JsonValueKind.Array)
        {
            foreach (var value in timeValues.EnumerateArray())
            {
                times.Add(ParseHour(value.GetString()));
            }
        }

        return new HourlyForecast(
            times,
            ReadSeries(hourly, "temperature_2m"),
            ReadSeries(hourly, "wind_speed_10m"),
            ReadSeries(hourly, "wind_direction_10m"));
    }

    private static IReadOnlyList<double?> ReadSeries(JsonElement hourly, string name)
    {
        if (!hourly.TryGetProperty(name, out var values) || values.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return values
            .EnumerateArray()
            .Select(value => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
                ? (double?)number
                : null)
            .ToList();
    }

    private static DateTimeOffset ParseHour(string? value) =>
        DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : DateTimeOffset.MinValue;

    private static (double? TemperatureC, double? WindSpeedKmh, double? WindFromDeg)? NearestHour(
        HourlyForecast forecast,
        DateTimeOffset eta)
    {
        var best = -1;
        var bestOffset = TimeSpan.MaxValue;
        for (var index = 0; index < forecast.Times.Count; index++)
        {
            var magnitude = (forecast.Times[index] - eta).Duration();
            if (magnitude < bestOffset)
            {
                bestOffset = magnitude;
                best = index;
            }
        }

        if (best < 0 || bestOffset > MaxHourOffset)
        {
            return null;
        }

        return (
            At(forecast.TemperatureC, best),
            At(forecast.WindSpeedKmh, best),
            At(forecast.WindFromDeg, best));
    }

    private static double? At(IReadOnlyList<double?> series, int index) =>
        index < series.Count ? series[index] : null;
}

