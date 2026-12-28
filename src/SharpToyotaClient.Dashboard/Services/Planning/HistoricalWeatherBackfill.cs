using System.Globalization;
using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>
/// Backfills the weather of older trips from the Open-Meteo historical forecast API, so the route
/// model can be calibrated on trips that were driven before the ambient probe existed.
/// </summary>
/// <remarks>
/// One request per trip (hourly temperature and wind for the departure day) and the result is stored in
/// <c>trip_weather</c> so it is never fetched twice. The run is capped, and a failing trip only costs
/// that trip: the calibration reports how many trips actually had weather.
/// </remarks>
public sealed class HistoricalWeatherBackfill(
    HttpClient httpClient,
    TripRepository trips,
    TripWeatherRepository weather,
    IOptions<PlanningOptions> options,
    ILogger<HistoricalWeatherBackfill> logger)
{
    /// <summary>Host used when <see cref="PlanningOptions.HistoricalWeatherBaseUrl"/> is empty.</summary>
    internal const string DefaultBaseUrl = "https://historical-forecast-api.open-meteo.com";

    /// <summary>Trips fetched per run, to stay friendly to the free API.</summary>
    internal const int MaxTripsPerRun = 60;

    /// <summary>Largest distance between a trip and the hourly value that is still accepted.</summary>
    internal static readonly TimeSpan MaxHourOffset = TimeSpan.FromHours(3);

    private readonly HttpClient _httpClient = httpClient;
    private readonly PlanningOptions _options = options.Value;

    /// <summary>Fetches and stores the weather for trips that do not have it yet.</summary>
    /// <param name="vin">Vehicle.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>How many trips were added.</returns>
    public async Task<int> BackfillAsync(string vin, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var all = await trips.QueryAllAsync(vin, now.AddDays(-120), now, cancellationToken).ConfigureAwait(false);
        var existing = await weather.GetForVehicleAsync(vin, cancellationToken).ConfigureAwait(false);

        var missing = all
            .Where(trip => trip.StartLat is not null && trip.StartLon is not null)
            .Where(trip => !existing.ContainsKey(trip.TripId))
            .Where(trip => trip.StartedUtc < now.AddHours(-2))
            .OrderByDescending(trip => trip.StartedUtc)
            .Take(MaxTripsPerRun)
            .ToList();

        var records = new List<TripWeatherRecord>(missing.Count);
        foreach (var trip in missing)
        {
            try
            {
                var json = await FetchAsync(trip, cancellationToken).ConfigureAwait(false);
                if (Build(json, trip, DateTimeOffset.UtcNow) is { } record)
                {
                    records.Add(record);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Historical weather for trip {TripId} unavailable", trip.TripId);
            }
        }

        if (records.Count > 0)
        {
            await weather.UpsertAsync(records, cancellationToken).ConfigureAwait(false);
        }

        logger.LogDebug(
            "Backfilled weather for {Count} of {Missing} trips of {Vin}",
            records.Count,
            missing.Count,
            vin);

        return records.Count;
    }

    /// <summary>Builds the historical forecast URI for a trip; visible to the tests.</summary>
    /// <param name="trip">Trip with a start position.</param>
    internal Uri BuildUri(TripRecord trip)
    {
        ArgumentNullException.ThrowIfNull(trip);

        var latitude = Math.Round(trip.StartLat ?? 0, 2, MidpointRounding.AwayFromZero);
        var longitude = Math.Round(trip.StartLon ?? 0, 2, MidpointRounding.AwayFromZero);
        var latitudeText = latitude.ToString("0.00", CultureInfo.InvariantCulture);
        var longitudeText = longitude.ToString("0.00", CultureInfo.InvariantCulture);
        var day = trip.StartedUtc.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var baseUrl = string.IsNullOrWhiteSpace(_options.HistoricalWeatherBaseUrl)
            ? DefaultBaseUrl
            : _options.HistoricalWeatherBaseUrl.TrimEnd('/');

        var query = $"{baseUrl}/v1/forecast?latitude={latitudeText}&longitude={longitudeText}" +
                    "&hourly=temperature_2m,wind_speed_10m,wind_direction_10m" +
                    $"&wind_speed_unit=kmh&timezone=UTC&start_date={day}&end_date={day}";

        return new Uri(query);
    }

    /// <summary>Picks the hour closest to the departure from a response; visible to the tests.</summary>
    /// <param name="json">Response body from the historical forecast API.</param>
    /// <param name="trip">Trip the values belong to.</param>
    /// <param name="fetchedUtc">Stored fetch timestamp.</param>
    internal static TripWeatherRecord? Build(string json, TripRecord trip, DateTimeOffset fetchedUtc)
    {
        ArgumentNullException.ThrowIfNull(trip);

        var forecasts = OpenMeteoRouteWeather.Parse(json);
        if (forecasts.Count == 0 || forecasts[0].Times.Count == 0)
        {
            return null;
        }

        var forecast = forecasts[0];
        var best = -1;
        var bestOffset = TimeSpan.MaxValue;
        for (var index = 0; index < forecast.Times.Count; index++)
        {
            var magnitude = (forecast.Times[index] - trip.StartedUtc).Duration();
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

        return new TripWeatherRecord(
            trip.TripId,
            trip.Vin,
            At(forecast.TemperatureC, best),
            At(forecast.WindSpeedKmh, best),
            At(forecast.WindFromDeg, best),
            fetchedUtc);
    }

    private async Task<string> FetchAsync(TripRecord trip, CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(BuildUri(trip), cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"Historical forecast returned {(int)response.StatusCode}.",
                inner: null,
                statusCode: response.StatusCode);
        }

        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    private static double? At(IReadOnlyList<double?> series, int index) =>
        index < series.Count ? series[index] : null;
}

