using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.Weather;

/// <summary>
/// Fills the ambient-temperature buckets automatically by asking a weather provider for the air
/// temperature at the vehicle's last known position.
/// </summary>
/// <remarks>
/// <para>
/// The configuration is re-read on every tick, so picking a different provider in Settings takes
/// effect without a restart. Disabled by default (<c>off</c>): Toyota does not report an outside
/// temperature, so out of the box the dashboard only accepts readings from MQTT or the JSON API.
/// </para>
/// <para>
/// A reading is only fetched when the vehicle has no ambient reading inside the configured cache
/// window. That single rule does two things: it keeps the request rate far below every free tier, and
/// it makes your own sensor win — as soon as MQTT or the API delivers a temperature, the probe stays
/// quiet.
/// </para>
/// <para>
/// Coordinates come from the last snapshot, rounded to two decimals by the client, or from a fixed
/// position when the vehicle's live location should not leave the host at all.
/// </para>
/// </remarks>
public sealed class WeatherProbe(
    WeatherSettingsProvider weatherSettings,
    AmbientWeatherRegistry registry,
    VehicleRepository vehicles,
    SnapshotRepository snapshots,
    EnergyRepository energy,
    EvAnalyticsService analytics,
    ILogger<WeatherProbe> logger) : BackgroundService
{
    /// <summary>Lowest accepted cache window; protects the free APIs from a misconfiguration.</summary>
    internal const int MinCacheMinutes = 5;

    /// <summary>Highest accepted cache window (one day).</summary>
    internal const int MaxCacheMinutes = 1440;

    /// <summary>Source key stored on the reading, so weather data is distinguishable from a sensor.</summary>
    internal const string Source = "weather";

    /// <summary>Coordinates closer to zero than this are treated as "not reported" (Null Island).</summary>
    private const double NullIslandTolerance = 0.0001;

    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Wake-up interval of the background loop. The configured cache window decides per vehicle
    /// whether a request is actually made, so a short tick keeps settings changes responsive without
    /// increasing the request rate.
    /// </summary>
    internal static TimeSpan Tick { get; } = TimeSpan.FromMinutes(5);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Give the host time to open the database and finish the first sync cycle.
            await Task.Delay(StartupDelay, stoppingToken).ConfigureAwait(false);

            using var timer = new PeriodicTimer(Tick);
            do
            {
                await PollAsync(stoppingToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    /// <summary>Runs one pass over every electric vehicle using the current settings.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    internal async Task PollAsync(CancellationToken cancellationToken)
    {
        var settings = await weatherSettings.GetAsync(cancellationToken).ConfigureAwait(false);
        var provider = WeatherProviders.Normalize(settings.Provider);

        if (provider is null)
        {
            if (!WeatherProviders.IsKnown(settings.Provider))
            {
                logger.LogWarning(
                    "Unknown weather provider '{Provider}'; automatic ambient temperature is disabled. " +
                    "Pick one of: off, {Providers}.",
                    settings.Provider,
                    string.Join(", ", WeatherProviders.All.Select(info => info.Key)));
            }

            return;
        }

        var client = registry.Resolve(provider);
        if (client is null)
        {
            logger.LogWarning("The weather provider '{Provider}' is not available in this build.", provider);
            return;
        }

        if (WeatherProviders.RequiresApiKey(provider) && !settings.HasApiKey)
        {
            logger.LogWarning(
                "{Provider} needs an API key; automatic ambient temperature is paused until one is saved in Settings.",
                provider);
            return;
        }

        var window = TimeSpan.FromMinutes(settings.CacheMinutes);
        var now = DateTimeOffset.UtcNow;
        var from = now - window;

        var knownVehicles = await vehicles.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var latest = await snapshots.GetLatestForAllAsync(cancellationToken).ConfigureAwait(false);

        foreach (var vehicle in knownVehicles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await PollVehicleAsync(client, settings, vehicle, latest, from, now, window, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Handles a single vehicle: position, freshness check, fetch and store.</summary>
    private async Task PollVehicleAsync(
        IAmbientWeatherClient client,
        WeatherSettings settings,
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
        var coordinates = ResolveCoordinates(settings.Latitude, settings.Longitude, snapshot);
        if (coordinates is null)
        {
            logger.LogDebug(
                "No usable position for {Vin}; skipping the weather lookup. " +
                "Set a fixed latitude/longitude in Settings to use a home location.",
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

        await StoreObservationAsync(client, vin, coordinates.Value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Fetches and stores one observation, swallowing (and logging) provider failures.</summary>
    private async Task StoreObservationAsync(
        IAmbientWeatherClient client,
        string vin,
        (double Latitude, double Longitude) coordinates,
        CancellationToken cancellationToken)
    {
        try
        {
            var observation = await client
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
        ResolveCoordinates(null, null, snapshot);

    /// <summary>Pure helper: a configured fixed position wins over the car's own position.</summary>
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
    /// <param name="latitude">Latitude in degrees.</param>
    /// <param name="longitude">Longitude in degrees.</param>
    internal static bool IsPlausible(double? latitude, double? longitude)
    {
        if (latitude is not (>= -90 and <= 90) || longitude is not (>= -180 and <= 180))
        {
            return false;
        }

        return Math.Abs(latitude.Value) > NullIslandTolerance || Math.Abs(longitude.Value) > NullIslandTolerance;
    }
}
