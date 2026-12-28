using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>
/// Turns a route plan request into a prediction for one vehicle: fetch the route, sample the forecast
/// along it, run the energy model and label the result.
/// </summary>
/// <remarks>
/// Nothing is stored: a plan is a calculation on demand. Routes are cached in memory for a few minutes
/// so a caller who tweaks the start SOC does not hit the provider again, and so a fair-use routing
/// host is not hammered from the UI.
/// </remarks>
public sealed class RoutePlannerService(
    RoutingProviderRegistry routing,
    IRouteWeatherSource weather,
    EvAnalyticsService analytics,
    EvSettingsProvider settings,
    SnapshotRepository snapshots,
    IOptions<PlanningOptions> options,
    ILogger<RoutePlannerService> logger)
{
    /// <summary>Waypoints (via points) allowed in one request.</summary>
    internal const int MaxWaypoints = 5;

    /// <summary>Number of forecast samples taken along the route.</summary>
    internal const int WeatherSampleCount = 8;

    /// <summary>Upper bound of the in-memory route cache.</summary>
    internal const int MaxCachedRoutes = 32;

    /// <summary>Days of trip history used to build the measured buckets.</summary>
    internal const int AnalysisDays = 90;

    private readonly ConcurrentDictionary<string, (DateTimeOffset ExpiresUtc, RoutePath Path)> _routes =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly PlanningOptions _options = options.Value;

    /// <summary>Number of routes currently cached; visible to the tests.</summary>
    internal int CachedRoutes => _routes.Count;

    /// <summary>Drops every cached route; visible to the tests.</summary>
    internal void ClearCache() => _routes.Clear();

    /// <summary>Calculates a plan for one vehicle.</summary>
    /// <param name="vehicle">Vehicle the plan is for; must be electric.</param>
    /// <param name="request">Request with the coordinates and planning options.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="PlanningException">The request cannot be planned as sent.</exception>
    /// <exception cref="RoutingException">The routing provider failed.</exception>
    public async Task<RoutePlan> PlanAsync(
        VehicleRecord vehicle,
        RoutePlanRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(request);

        Validate(request);

        if (!vehicle.IsElectric)
        {
            throw new PlanningException(
                "not_an_ev",
                $"Vehicle {vehicle.Vin} is not electric, so a range plan is not available.");
        }

        var provider = routing.Resolve(request.Provider)
            ?? throw new PlanningException(
                "planning_disabled",
                "No routing provider is configured. Set PLANNING_PROVIDER to brouter or openrouteservice.");

        var path = await ResolveRouteAsync(provider, request.AllPoints(), cancellationToken).ConfigureAwait(false);
        var parameters = await settings.GetAsync(vehicle.Vin, cancellationToken).ConfigureAwait(false);
        var report = await analytics
            .BuildReportAsync(vehicle.Vin, AnalysisDays, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        var startSoc = await ResolveStartSocAsync(vehicle.Vin, request.StartSocPercent, cancellationToken)
            .ConfigureAwait(false);
        var reserve = Math.Clamp(request.ReserveSocPercent ?? _options.ReserveSocPercent, 0, 50);
        var departure = request.DepartureUtc ?? DateTimeOffset.UtcNow;

        var forecast = await BuildForecastAsync(path, departure, cancellationToken).ConfigureAwait(false);

        var inputs = new RouteEnergyInputs(
            parameters,
            report.SpeedBuckets,
            report.TemperatureBuckets,
            startSoc,
            StyleFactor: Math.Clamp(request.StyleFactor ?? 1.0, 0.8, 1.3),
            MassKg: Math.Clamp(request.MassKg ?? _options.MassKg, 1000, 3500),
            Cda: _options.Cda,
            AuxKw: _options.AuxKw,
            ClimateKw: _options.ClimateKw,
            ClimateOn: request.ClimateOn ?? false);

        var outcome = RouteEnergyModel.Calculate(path, forecast.Samples, inputs, reserve);

        var warnings = new List<PlanWarning>(outcome.Warnings);
        if (forecast.Warning is not null)
        {
            warnings.Add(forecast.Warning);
        }

        var consumption = path.DistanceKm > 0 ? outcome.EnergyKwh / path.DistanceKm * 100 : 0;

        logger.LogInformation(
            "Planned {DistanceKm} km for {Vin} via {Provider}: {EnergyKwh} kWh, arrival {ArrivalSoc}%",
            path.DistanceKm,
            vehicle.Vin,
            path.Provider,
            outcome.EnergyKwh,
            outcome.ArrivalSocPercent);

        return new RoutePlan(
            vehicle.Vin,
            parameters.ProfileName,
            path.Provider,
            path.Profile,
            path.DistanceKm,
            path.DurationMinutes,
            outcome.EnergyKwh,
            Math.Round(consumption, 1),
            Math.Round(startSoc, 1),
            outcome.ArrivalSocPercent,
            reserve,
            outcome.ArrivalSocPercent >= reserve,
            outcome.Quality,
            forecast.State,
            path.HasElevation ? "provider" : "unavailable",
            outcome.Legs,
            warnings,
            DateTimeOffset.UtcNow);
    }

    /// <summary>Rejects requests that cannot be planned; visible to the tests.</summary>
    /// <param name="request">Request to validate.</param>
    /// <exception cref="PlanningException">The request is not usable.</exception>
    internal static void Validate(RoutePlanRequest request)
    {
        if (request.Origin is null || request.Destination is null)
        {
            throw new PlanningException("invalid_request", "Both origin and destination are required.");
        }

        if (request.AllPoints().Any(point => point is null || !point.IsValid))
        {
            throw new PlanningException("invalid_request", "Every coordinate must be a valid WGS84 position.");
        }

        if (request.Waypoints is { Count: > MaxWaypoints })
        {
            throw new PlanningException(
                "invalid_request",
                $"At most {MaxWaypoints} waypoints are supported.");
        }

        if (Math.Abs(request.Origin.Latitude - request.Destination.Latitude) < 1e-5 &&
            Math.Abs(request.Origin.Longitude - request.Destination.Longitude) < 1e-5)
        {
            throw new PlanningException("invalid_request", "Origin and destination are the same position.");
        }

        if (request.Provider is { } provider && !PlanningProviders.IsKnown(provider))
        {
            throw new PlanningException("invalid_request", $"Unknown routing provider '{provider}'.");
        }
    }

    private async Task<RoutePath> ResolveRouteAsync(
        IRouteProvider provider,
        IReadOnlyList<GeoPoint> points,
        CancellationToken cancellationToken)
    {
        var key = string.Join(
            "|",
            new[] { provider.Name, provider.Profile }
                .Concat(points.Select(point => string.Create(
                    CultureInfo.InvariantCulture,
                    $"{point.Latitude:0.#####},{point.Longitude:0.#####}"))));

        if (_routes.TryGetValue(key, out var cached) && cached.ExpiresUtc > DateTimeOffset.UtcNow)
        {
            return cached.Path;
        }

        var path = await provider.GetRouteAsync(points, cancellationToken).ConfigureAwait(false);
        if (_routes.Count >= MaxCachedRoutes)
        {
            Prune(keep: MaxCachedRoutes / 2);
        }

        var ttl = Math.Clamp(_options.CacheMinutes, 0, 120);
        _routes[key] = (DateTimeOffset.UtcNow.AddMinutes(ttl), path);
        return path;
    }

    private void Prune(int keep)
    {
        var survivors = _routes
            .OrderByDescending(entry => entry.Value.ExpiresUtc)
            .Take(keep)
            .Select(entry => entry.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var key in _routes.Keys.Where(key => !survivors.Contains(key)).ToList())
        {
            _routes.TryRemove(key, out _);
        }
    }

    private async Task<double> ResolveStartSocAsync(
        string vin,
        double? requested,
        CancellationToken cancellationToken)
    {
        if (requested is { } value)
        {
            return Math.Clamp(value, 0, 100);
        }

        var snapshot = await snapshots.GetLatestAsync(vin, cancellationToken).ConfigureAwait(false);
        return snapshot?.BatteryLevel is { } soc ? Math.Clamp(soc, 0, 100) : 80;
    }

    private async Task<(IReadOnlyList<RouteWeatherSample> Samples, string State, PlanWarning? Warning)> BuildForecastAsync(
        RoutePath path,
        DateTimeOffset departure,
        CancellationToken cancellationToken)
    {
        if (!weather.IsAvailable)
        {
            return ([], "unavailable", new PlanWarning(
                "weather_unavailable",
                "No forecast source is configured; temperature and wind are not included."));
        }

        if (departure > DateTimeOffset.UtcNow.AddDays(Math.Max(1, _options.WeatherHorizonDays)))
        {
            return ([], "beyond_horizon", new PlanWarning(
                "weather_beyond_horizon",
                "The departure is beyond the forecast horizon; temperature and wind are not included."));
        }

        try
        {
            var filled = await weather
                .GetAlongAsync(BuildSamples(path, departure), cancellationToken)
                .ConfigureAwait(false);

            var hasValues = filled.Any(sample => sample.TemperatureC is not null || sample.WindSpeedKmh is not null);
            return hasValues
                ? (filled, "forecast", null)
                : ([], "unavailable", new PlanWarning(
                    "weather_unavailable",
                    "The forecast returned no usable values; temperature and wind are not included."));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Route forecast unavailable for {Provider} route", path.Provider);
            return ([], "unavailable", new PlanWarning(
                "weather_unavailable",
                "The forecast service could not be reached; temperature and wind are not included."));
        }
    }

    private static IReadOnlyList<RouteWeatherSample> BuildSamples(RoutePath path, DateTimeOffset departure)
    {
        var geometry = path.Geometry;
        if (geometry.Count < 2 || path.DistanceKm <= 0 || path.DurationMinutes <= 0)
        {
            return [];
        }

        var cumulative = new double[geometry.Count];
        for (var index = 1; index < geometry.Count; index++)
        {
            cumulative[index] = cumulative[index - 1] + RouteGeometry.DistanceKm(
                geometry[index - 1].Latitude,
                geometry[index - 1].Longitude,
                geometry[index].Latitude,
                geometry[index].Longitude);
        }

        var total = cumulative[^1];
        if (total <= 0)
        {
            return [];
        }

        var samples = new List<RouteWeatherSample>(WeatherSampleCount);
        for (var index = 0; index < WeatherSampleCount; index++)
        {
            var fraction = index / (double)(WeatherSampleCount - 1);
            samples.Add(new RouteWeatherSample(
                PointAt(geometry, cumulative, total * fraction),
                Math.Round(path.DistanceKm * fraction, 1),
                departure.AddMinutes(path.DurationMinutes * fraction),
                null,
                null,
                null));
        }

        return samples;
    }

    private static GeoPoint PointAt(
        IReadOnlyList<GeoPoint> geometry,
        IReadOnlyList<double> cumulative,
        double targetKm)
    {
        for (var index = 1; index < cumulative.Count; index++)
        {
            if (cumulative[index] < targetKm)
            {
                continue;
            }

            var span = cumulative[index] - cumulative[index - 1];
            var share = span > 0 ? (targetKm - cumulative[index - 1]) / span : 0;
            var from = geometry[index - 1];
            var to = geometry[index];

            return new GeoPoint(
                from.Latitude + ((to.Latitude - from.Latitude) * share),
                from.Longitude + ((to.Longitude - from.Longitude) * share),
                from.ElevationM is { } start && to.ElevationM is { } end
                    ? start + ((end - start) * share)
                    : from.ElevationM);
        }

        return geometry[^1];
    }
}

