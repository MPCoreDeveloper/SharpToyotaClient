using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>How far the calibration data for one vehicle is.</summary>
/// <param name="Trips">Trips in the analysis window.</param>
/// <param name="WithWeather">Trips with stored historical weather.</param>
/// <param name="WithEnergy">Trips with a derived energy figure.</param>
/// <param name="Usable">Trips usable for the fit (weather, energy and a speed).</param>
/// <param name="MinSamples">Trips the fit needs.</param>
public sealed record CalibrationReadiness(int Trips, int WithWeather, int WithEnergy, int Usable, int MinSamples)
{
    /// <summary>True when enough trips are usable for a fit.</summary>
    public bool CanFit => Usable >= MinSamples;
}

/// <summary>
/// Reads, fits, stores and resets the per-vehicle route calibration. The model lives in
/// <c>app_settings</c> under <c>route.model.&lt;VIN&gt;</c> as versioned JSON.
/// </summary>
public sealed class RouteCalibrationService(
    SettingsRepository settings,
    TripRepository trips,
    EnergyRepository energy,
    TripWeatherRepository weather,
    HistoricalWeatherBackfill backfill,
    IOptions<PlanningOptions> options,
    ILogger<RouteCalibrationService> logger)
{
    /// <summary>Analysis window of the fit, in days.</summary>
    internal const int AnalysisDays = 120;

    /// <summary>Settings key of the stored model for one vehicle.</summary>
    /// <param name="vin">Vehicle.</param>
    public static string ModelKey(string vin) => $"route.model.{vin.Trim().ToUpperInvariant()}";

    /// <summary>Returns the stored model, or <see langword="null"/> when there is none.</summary>
    /// <param name="vin">Vehicle.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<RouteCalibrationModel?> GetAsync(string vin, CancellationToken cancellationToken = default)
    {
        var json = await settings.GetAsync(ModelKey(vin), cancellationToken).ConfigureAwait(false);
        return RouteCalibrationModel.FromJson(json);
    }

    /// <summary>Removes the stored model, so the planner falls back to the measured buckets.</summary>
    /// <param name="vin">Vehicle.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task ResetAsync(string vin, CancellationToken cancellationToken = default) =>
        settings.SetAsync(ModelKey(vin), string.Empty, cancellationToken);

    /// <summary>Reports how many trips can feed the fit.</summary>
    /// <param name="vin">Vehicle.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<CalibrationReadiness> GetReadinessAsync(
        string vin,
        CancellationToken cancellationToken = default)
    {
        var (list, samples) = await LoadAsync(vin, cancellationToken).ConfigureAwait(false);
        var weatherMap = await weather.GetForVehicleAsync(vin, cancellationToken).ConfigureAwait(false);
        var window = list.Where(trip => trip.StartedUtc >= DateTimeOffset.UtcNow.AddDays(-AnalysisDays)).ToList();
        var withWeather = window.Count(trip => weatherMap.ContainsKey(trip.TripId));

        return new CalibrationReadiness(
            window.Count,
            withWeather,
            samples.Count,
            samples.Count,
            RouteCalibration.MinSamples);
    }

    /// <summary>Fits the model on the stored trips and saves it.</summary>
    /// <param name="vin">Vehicle.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="PlanningException">Not enough data, or the fit left the physical range.</exception>
    public async Task<RouteCalibrationModel> FitAsync(string vin, CancellationToken cancellationToken = default)
    {
        await backfill.BackfillAsync(vin, cancellationToken).ConfigureAwait(false);

        var (_, samples) = await LoadAsync(vin, cancellationToken).ConfigureAwait(false);
        var values = samples.Values.ToList();
        if (values.Count < RouteCalibration.MinSamples)
        {
            throw new PlanningException(
                "calibration_not_possible",
                string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"{values.Count} trips have weather and energy; at least {RouteCalibration.MinSamples} are needed."));
        }

        var mass = Math.Clamp(options.Value.MassKg, 1000, 3500);
        var windFactor = RouteEnergyModel.WindToRoadFactor;
        var fit = RouteCalibration.Fit(values, mass, windFactor)
            ?? throw new PlanningException(
                "calibration_not_possible",
                "The fit could not be solved with the available trips.");

        if (!fit.Plausible)
        {
            throw new PlanningException(
                "calibration_implausible",
                string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"The fit left the physical range (Crr {fit.Crr:0.00000}, CdA {fit.Cda:0.000}, aux {fit.AuxKw:0.00} kW)."));
        }

        var model = new RouteCalibrationModel(
            vin,
            fit.Crr,
            fit.Cda,
            fit.AuxKw,
            fit.HeatKwPerC,
            mass,
            windFactor,
            fit.Samples,
            fit.HoldoutSamples,
            fit.RmseKwhPer100Km,
            fit.R2,
            DateTimeOffset.UtcNow,
            RouteCalibrationModel.CurrentVersion);

        await settings.SetAsync(ModelKey(vin), model.ToJson(), cancellationToken).ConfigureAwait(false);

        logger.LogInformation(
            "Calibrated {Vin}: Crr {Crr}, CdA {Cda}, aux {Aux} kW, RMSE {Rmse} kWh/100 km on {Holdout} held-out trips",
            vin,
            model.Crr,
            model.Cda,
            model.AuxKw,
            model.RmseKwhPer100Km,
            model.HoldoutSamples);

        return model;
    }

    private async Task<(IReadOnlyList<TripRecord> Trips, Dictionary<string, CalibrationSample> Samples)> LoadAsync(
        string vin,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var from = now.AddDays(-AnalysisDays);

        var list = await trips.QueryAllAsync(vin, from, now, cancellationToken).ConfigureAwait(false);
        var weatherMap = await weather.GetForVehicleAsync(vin, cancellationToken).ConfigureAwait(false);
        var energyRows = await energy.GetTripEnergyAsync(vin, from, now, cancellationToken).ConfigureAwait(false);

        var energyByTrip = energyRows
            .GroupBy(row => row.TripId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        var samples = new Dictionary<string, CalibrationSample>(StringComparer.OrdinalIgnoreCase);
        foreach (var trip in list)
        {
            if (!weatherMap.TryGetValue(trip.TripId, out var reading) ||
                reading.TempC is not { } temperature ||
                reading.WindKmh is not { } windSpeed ||
                reading.WindFromDeg is not { } windFrom)
            {
                continue;
            }

            if (!energyByTrip.TryGetValue(trip.TripId, out var tripEnergy) ||
                trip.AvgSpeedKmh is not { } speed)
            {
                continue;
            }

            samples[trip.TripId] = new CalibrationSample(
                trip.DistanceKm,
                speed,
                RouteEnergyModel.HeadwindKmh(windSpeed, windFrom, Bearing(trip)),
                temperature,
                tripEnergy.EnergyKwh);
        }

        return (list, samples);
    }

    private static double Bearing(TripRecord trip) =>
        trip.StartLat is { } startLat &&
        trip.StartLon is { } startLon &&
        trip.EndLat is { } endLat &&
        trip.EndLon is { } endLon
            ? RouteMath.BearingDegrees(new GeoPoint(startLat, startLon), new GeoPoint(endLat, endLon))
            : 0;
}

