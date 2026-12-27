using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.Weather;

/// <summary>
/// Fills the ambient-temperature buckets automatically by asking a weather service for the air
/// temperature at the vehicle's last known position.
/// </summary>
/// <remarks>
/// <para>
/// Disabled by default (<c>WEATHER_PROVIDER=off</c>): Toyota does not report an outside temperature,
/// so out of the box the dashboard only accepts readings from MQTT or the JSON API. Setting
/// <c>WEATHER_PROVIDER=open-meteo</c> adds a keyless provider that needs no account.
/// </para>
/// <para>
/// A reading is only fetched when the vehicle has no ambient reading inside the cache window. That
/// single rule does two things: it keeps the request rate far below the free tier, and it makes your
/// own sensor win — as soon as MQTT or the API delivers a temperature, the probe stays quiet.
/// </para>
/// <para>
/// Coordinates come from the last snapshot, rounded to two decimals, or from a fixed
/// <c>WEATHER_LATITUDE</c>/<c>WEATHER_LONGITUDE</c> pair when the vehicle's live position should not
/// leave the host at all.
/// </para>
/// </remarks>
public sealed class WeatherProbe(
    IOptions<DashboardOptions> options,
    IAmbientWeatherClient weather,
    VehicleRepository vehicles,
    SnapshotRepository snapshots,
    EnergyRepository energy,
    EvAnalyticsService analytics,
    ILogger<WeatherProbe> logger) : BackgroundService
{
    /// <summary>Lowest accepted cache window; protects the free API from a misconfiguration.</summary>
    internal const int MinCacheMinutes = 5;

    /// <summary>Highest accepted cache window (one day).</summary>
    internal const int MaxCacheMinutes = 1440;

    /// <summary>Coordinates closer to zero than this are treated as "not reported" (Null Island).</summary>
    private const double NullIslandTolerance = 0.0001;

    /// <summary>Source key stored on the reading, so weather data is distinguishable from a sensor.</summary>
    internal const string Source = "weather";

    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(15);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var cacheMinutes = LogStartupAndGetInterval();
        if (cacheMinutes is null)
        {
            return;
        }

        try
        {
            // Give the host time to open the database and finish the first sync cycle.
            await Task.Delay(StartupDelay, stoppingToken).ConfigureAwait(false);

            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(cacheMinutes.Value));
            do
            {
                await PollAsync(cacheMinutes.Value, stoppingToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    /// <summary>
    /// Validates the configured provider and returns the poll interval in minutes, or
    /// <see langword="null"/> when the probe must stay idle.
    /// </summary>
    private int? LogStartupAndGetInterval()
    {
        var configured = options.Value.WeatherProvider;

        if (!WeatherProviders.IsKnown(configured))
        {
            logger.LogWarning(
                "Unknown weather provider '{Provider}'; automatic ambient temperature is disabled. " +
                "Use 'off' or '{OpenMeteo}'.",
                configured,
                WeatherProviders.OpenMeteo);
            return null;
        }

        if (WeatherProviders.Normalize(configured) is not { } provider)
        {
            logger.LogDebug("Automatic ambient temperature is disabled (WEATHER_PROVIDER=off).");
            return null;
        }

        var cacheMinutes = Math.Clamp(
            options.Value.WeatherCacheMinutes,
            MinCacheMinutes,
            MaxCacheMinutes);

        logger.LogInformation(
            "Automatic ambient temperature via {Provider}, at most one reading per vehicle per {Minutes} minute(s).",
            provider,
            cacheMinutes);

        return cacheMinutes;
    }

    /// <summary>Fetches one reading per electric vehicle that has no recent ambient temperature.</summary>
    /// <param name="cacheMinutes">Cache window; also the age at which a reading is considered fresh.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    internal async Task PollAsync(int cacheMinutes, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var from = now.AddMinutes(-cacheMinutes);
        var window = TimeSpan.FromMinutes(cacheMinutes);

        var knownVehicles = await vehicles.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var latest = await snapshots.GetLatestForAllAsync(cancellationToken).ConfigureAwait(false);

        foreach (var vehicle in knownVehicles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await PollVehicleAsync(vehicle, latest, from, now, window, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Handles a single vehicle: position, freshness check, fetch and store.</summary>
    private async Task PollVehicleAsync(
        VehicleRecord vehicle,
        IReadOnlyDictionary<string, SnapshotRecord> latest,
        DateTimeOffset from,
        DateTimeOffset now,
        TimeSpan window,
        CancellationToken cancellationToken)
    {
        var vin = vehicle.Vin;
        if (string.IsNullOrWhiteSpace(vin) || !vehicle.IsElectric)
        {
            return;
        }

        SnapshotRecord? snapshot = latest.TryGetValue(vin, out var found) ? found : null;
        var coordinates = ResolveCoordinates(snapshot);
        if (coordinates is null)
        {
            logger.LogDebug(
                "No usable position for {Vin}; skipping the weather lookup. " +
                "Set WEATHER_LATITUDE and WEATHER_LONGITUDE to use a fixed location.",
                vin);
            return;
        }

        var existing = await energy
            .GetAmbientTemperaturesAsync(vin, from, now, cancellationToken)
            .ConfigureAwait(false);

        if (existing.Count > 0)
        {
            logger.LogDebug(
                "{Vin} already has an ambient reading within {Minutes} minute(s); the weather service is not needed.",
                vin,
                (int)window.TotalMinutes);
            return;
        }

        await StoreObservationAsync(vin, coordinates.Value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Fetches and stores one observation, swallowing (and logging) provider failures.</summary>
    private async Task StoreObservationAsync(
        string vin,
        (double Latitude, double Longitude) coordinates,
        CancellationToken cancellationToken)
    {
        try
        {
            var observation = await weather
                .GetCurrentAsync(coordinates.Latitude, coordinates.Longitude, cancellationToken)
                .ConfigureAwait(false);

            await analytics
                .AddAmbientTemperatureAsync(vin, observation.TempC, Source, cancellationToken)
                .ConfigureAwait(false);

            logger.LogInformation(
                "Ambient temperature for {Vin}: {TempC} °C from {Provider}.",
                vin,
                observation.TempC,
                observation.Source);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            // A weather outage must never take the sync or the UI down: log and try again next tick.
            logger.LogWarning(ex, "Could not read the ambient temperature for {Vin}.", vin);
        }
    }

    /// <summary>
    /// Picks the configured fixed position when it is plausible, otherwise the last known vehicle
    /// position. Returns <see langword="null"/> when neither is usable.
    /// </summary>
    internal (double Latitude, double Longitude)? ResolveCoordinates(SnapshotRecord? snapshot) =>
        ResolveCoordinates(options.Value.WeatherLatitude, options.Value.WeatherLongitude, snapshot);

    /// <summary>Pure helper behind <see cref="ResolveCoordinates(SnapshotRecord?)"/>.</summary>
    /// <param name="fixedLatitude">Configured latitude, if any.</param>
    /// <param name="fixedLongitude">Configured longitude, if any.</param>
    /// <param name="snapshot">Last snapshot, used when no fixed position is configured.</param>
    internal static (double Latitude, double Longitude)? ResolveCoordinates(
        double? fixedLatitude,
        double? fixedLongitude,
        SnapshotRecord? snapshot)
    {
        if (IsPlausible(fixedLatitude, fixedLongitude))
        {
            return (fixedLatitude!.Value, fixedLongitude!.Value);
        }

        if (IsPlausible(snapshot?.Latitude, snapshot?.Longitude))
        {
            return (snapshot!.Latitude!.Value, snapshot.Longitude!.Value);
        }

        return null;
    }

    /// <summary>
    /// True when the pair is inside the valid range and is not the "0,0" placeholder some APIs report
    /// when they have no fix.
    /// </summary>
    internal static bool IsPlausible(double? latitude, double? longitude)
    {
        if (latitude is not (>= -90 and <= 90) || longitude is not (>= -180 and <= 180))
        {
            return false;
        }

        return Math.Abs(latitude.Value) > NullIslandTolerance || Math.Abs(longitude.Value) > NullIslandTolerance;
    }
}
