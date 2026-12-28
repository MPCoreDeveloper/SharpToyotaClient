using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services.Planning;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>The self-calibrating route model: fit, guards, storage, backfill parsing and planner use.</summary>
public sealed class CalibrationTests
{
    private static RouteCalibrationModel Truth() => new(
        Vin: "VIN1",
        Crr: 0.0092,
        Cda: 0.72,
        AuxKw: 0.45,
        HeatKwPerC: 0.028,
        MassKg: 1950,
        WindFactor: RouteEnergyModel.WindToRoadFactor,
        Samples: 0,
        HoldoutSamples: 0,
        RmseKwhPer100Km: 0,
        R2: 0,
        FittedUtc: DateTimeOffset.UtcNow,
        Version: RouteCalibrationModel.CurrentVersion);

    private static List<CalibrationSample> Samples(RouteCalibrationModel truth, int count = 60)
    {
        var random = new Random(42);
        var list = new List<CalibrationSample>(count);
        for (var index = 0; index < count; index++)
        {
            var speed = 40 + (random.NextDouble() * 80);
            var temperature = -5 + (random.NextDouble() * 35);
            var headwind = -20 + (random.NextDouble() * 40);
            var distance = 10 + (random.NextDouble() * 50);
            var energy = truth.ConsumptionPerKm(speed, headwind, temperature) * distance;
            list.Add(new CalibrationSample(distance, speed, headwind, temperature, energy));
        }

        return list;
    }

    private static TripRecord Trip(DateTimeOffset started) => new()
    {
        TripId = "T1",
        Vin = "VIN1",
        StartedUtc = started,
        DistanceKm = 20,
        DurationMinutes = 25,
        AvgSpeedKmh = 48,
        StartLat = 52.0907,
        StartLon = 5.1214,
        EndLat = 52.2,
        EndLon = 5.2,
        SyncedUtc = DateTimeOffset.UtcNow,
    };

    [Fact]
    public void The_fit_recovers_the_coefficients_of_the_synthetic_trips()
    {
        var truth = Truth();
        var fit = RouteCalibration.Fit(Samples(truth), truth.MassKg, truth.WindFactor);

        Assert.NotNull(fit);
        Assert.True(fit.Plausible);
        Assert.Equal(0.0092, fit.Crr, 2);
        Assert.Equal(0.72, fit.Cda, 2);
        Assert.Equal(0.45, fit.AuxKw, 1);
        Assert.Equal(0.028, fit.HeatKwPerC, 3);
        Assert.InRange(fit.RmseKwhPer100Km, 0, 0.05);
        Assert.InRange(fit.R2, 0.99, 1.0);
        Assert.True(fit.Samples >= 45);
        Assert.True(fit.HoldoutSamples >= 4);
    }

    [Fact]
    public void Too_few_trips_do_not_produce_a_fit()
    {
        var truth = Truth();

        Assert.Null(RouteCalibration.Fit(Samples(truth, 24), truth.MassKg, truth.WindFactor));
        Assert.Null(RouteCalibration.Fit([], truth.MassKg, truth.WindFactor));
    }

    [Fact]
    public void Implausible_coefficients_are_flagged()
    {
        Assert.False((Truth() with { Crr = 0.4 }).IsPlausible);
        Assert.False((Truth() with { Cda = 3.0 }).IsPlausible);
        Assert.False((Truth() with { AuxKw = 9 }).IsPlausible);
        Assert.True(Truth().IsPlausible);
    }

    [Fact]
    public void The_model_round_trips_through_json_and_rejects_other_versions()
    {
        var truth = Truth() with { Samples = 48, HoldoutSamples = 12, RmseKwhPer100Km = 1.2, R2 = 0.93 };

        var parsed = RouteCalibrationModel.FromJson(truth.ToJson());

        Assert.NotNull(parsed);
        Assert.Equal(truth.Crr, parsed.Crr);
        Assert.Equal(truth.Samples, parsed.Samples);
        Assert.Null(RouteCalibrationModel.FromJson(truth.ToJson().Replace("v1", "v0")));
        Assert.Null(RouteCalibrationModel.FromJson("not json"));
        Assert.Null(RouteCalibrationModel.FromJson(null));
    }

    [Fact]
    public void Consumption_grows_with_speed_and_headwind()
    {
        var model = Truth();

        var city = model.ConsumptionPerKm(50, 0, 20);
        var motorway = model.ConsumptionPerKm(120, 0, 20);
        var headwind = model.ConsumptionPerKm(120, 30, 20);
        var tailwind = model.ConsumptionPerKm(120, -30, 20);
        var cold = model.ConsumptionPerKm(120, 0, -5);

        Assert.True(motorway > city);
        Assert.True(headwind > motorway);
        Assert.True(tailwind < motorway);
        Assert.True(cold > motorway);
    }

    [Fact]
    public void The_historical_backfill_picks_the_hour_closest_to_the_departure()
    {
        const string json = """
            {"hourly":{"time":["2026-12-01T08:00","2026-12-01T09:00","2026-12-01T10:00"],
                       "temperature_2m":[3.5,4.0,5.0],
                       "wind_speed_10m":[16.0,18.0,20.0],
                       "wind_direction_10m":[220,225,230]}}
            """;

        var trip = Trip(new DateTimeOffset(2026, 12, 1, 9, 20, 0, TimeSpan.Zero));
        var record = HistoricalWeatherBackfill.Build(json, trip, DateTimeOffset.UtcNow);

        Assert.NotNull(record);
        Assert.Equal("T1", record.TripId);
        Assert.Equal(4.0, record.TempC);
        Assert.Equal(18.0, record.WindKmh);
        Assert.Equal(225, record.WindFromDeg);
    }

    [Fact]
    public void A_response_that_is_hours_away_is_ignored()
    {
        const string json = """
            {"hourly":{"time":["2026-12-01T00:00"],
                       "temperature_2m":[3.5],
                       "wind_speed_10m":[16.0],
                       "wind_direction_10m":[220]}}
            """;

        var trip = Trip(new DateTimeOffset(2026, 12, 1, 9, 20, 0, TimeSpan.Zero));

        Assert.Null(HistoricalWeatherBackfill.Build(json, trip, DateTimeOffset.UtcNow));
        Assert.Null(HistoricalWeatherBackfill.Build("""{"hourly":{}}""", trip, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void The_historical_request_carries_rounded_coordinates_and_the_trip_day()
    {
        var options = Microsoft.Extensions.Options.Options.Create(new PlanningOptions());
        var backfill = new HistoricalWeatherBackfill(
            new HttpClient(),
            null!,
            null!,
            options,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<HistoricalWeatherBackfill>.Instance);

        var uri = backfill
            .BuildUri(Trip(new DateTimeOffset(2026, 12, 1, 9, 20, 0, TimeSpan.Zero)))
            .ToString();

        Assert.StartsWith("https://historical-forecast-api.open-meteo.com/v1/forecast?", uri, StringComparison.Ordinal);
        Assert.Contains("latitude=52.09", uri, StringComparison.Ordinal);
        Assert.Contains("longitude=5.12", uri, StringComparison.Ordinal);
        Assert.Contains("start_date=2026-12-01", uri, StringComparison.Ordinal);
        Assert.Contains("wind_speed_unit=kmh", uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Trip_weather_round_trips_and_can_be_cleared()
    {
        await using var db = new TestDatabase();
        var repository = new TripWeatherRepository(db.Database);

        await repository.UpsertAsync(
        [
            new TripWeatherRecord("T1", "VIN1", 4.5, 18, 225, DateTimeOffset.UtcNow),
            new TripWeatherRecord("T2", "VIN2", 9.5, 12, 90, DateTimeOffset.UtcNow),
        ]);

        var stored = await repository.GetForVehicleAsync("VIN1");

        var record = Assert.Single(stored).Value;
        Assert.Equal(4.5, record.TempC);
        Assert.Equal(225, record.WindFromDeg);

        await repository.UpsertAsync([new TripWeatherRecord("T1", "VIN1", 6.0, 10, 180, DateTimeOffset.UtcNow)]);
        Assert.Equal(6.0, Assert.Single(await repository.GetForVehicleAsync("VIN1")).Value.TempC);

        await repository.ClearAsync("VIN1");
        Assert.Empty(await repository.GetForVehicleAsync("VIN1"));
        Assert.Single(await repository.GetForVehicleAsync("VIN2"));
    }

    [Fact]
    public void The_energy_model_prefers_the_calibrated_model()
    {
        var parameters = new EvParameters(64, 0.3, 90, 95, ReferenceKwhPer100Km: 18.3, ProfileName: "bz4x");
        var path = new RoutePath(
            "test",
            "car-eco",
            100,
            60,
            [new GeoPoint(52, 5, 10), new GeoPoint(52.9, 5, 10)],
            Enumerable
                .Range(0, 10)
                .Select(index => new RouteSegment(10, 6, 100, "motorway", 0, 0, 0, new GeoPoint(52 + (index * 0.09), 5, 10)))
                .ToList());

        var withBuckets = RouteEnergyModel.Calculate(
            path,
            [new RouteWeatherSample(new GeoPoint(52, 5), 50, DateTimeOffset.UtcNow, 12, 20, 270)],
            new RouteEnergyInputs(parameters, [], [], 80),
            10);

        var calibrated = RouteEnergyModel.Calculate(
            path,
            [new RouteWeatherSample(new GeoPoint(52, 5), 50, DateTimeOffset.UtcNow, 12, 20, 270)],
            new RouteEnergyInputs(parameters, [], [], 80, Calibration: Truth()),
            10);

        Assert.Equal("estimated_from_reference", withBuckets.Quality);
        Assert.Equal("calibrated", calibrated.Quality);
        Assert.DoesNotContain(calibrated.Warnings, warning => warning.Code == "estimated_from_reference");
        Assert.NotEqual(withBuckets.EnergyKwh, calibrated.EnergyKwh);
    }
}

