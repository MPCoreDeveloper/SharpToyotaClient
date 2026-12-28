using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services.Planning;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>End-to-end planning with fake providers: no network, real database.</summary>
public sealed class RoutePlannerServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private sealed class FakeRouteProvider(RoutePath path) : IRouteProvider
    {
        public string Name => PlanningProviders.BRouter;

        public bool IsConfigured => true;

        public string Profile => path.Profile;

        public Task<RoutePath> GetRouteAsync(
            IReadOnlyList<GeoPoint> waypoints,
            CancellationToken cancellationToken = default) => Task.FromResult(path);
    }

    private sealed class FakeWeather : IRouteWeatherSource
    {
        public bool IsAvailable => true;

        public Task<IReadOnlyList<RouteWeatherSample>> GetAlongAsync(
            IReadOnlyList<RouteWeatherSample> samples,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RouteWeatherSample>>(
                samples
                    .Select(sample => sample with
                    {
                        TemperatureC = 12,
                        WindSpeedKmh = 20,
                        WindFromDeg = 270,
                    })
                    .ToList());
    }

    private sealed class FakeChargers(IReadOnlyList<ChargePoint> points) : IChargePointSource
    {
        public string Name => "fake";

        public bool IsConfigured => true;

        public Task<IReadOnlyList<ChargePoint>> FindAlongAsync(
            RoutePath path,
            double corridorKm,
            CancellationToken cancellationToken = default) => Task.FromResult(points);
    }

    private static VehicleRecord Vehicle(bool electric = true) => new(
        "VIN1",
        "Test car",
        "bZ4X",
        2024,
        electric,
        true,
        true,
        Now.AddDays(-30),
        Now);

    private static RoutePath Route(double distanceKm)
    {
        const int steps = 70;
        var perStep = distanceKm / steps;
        var latitudePerKm = 1 / 111.2;

        var geometry = Enumerable
            .Range(0, steps + 1)
            .Select(index => new GeoPoint(52 + (index * perStep * latitudePerKm), 5, 10))
            .ToList();

        var segments = Enumerable
            .Range(0, steps)
            .Select(index => new RouteSegment(perStep, perStep, 100, "motorway", 0, 0, 0, geometry[index]))
            .ToList();

        return new RoutePath("test", "car-eco", distanceKm, distanceKm, geometry, segments);
    }

    private static IReadOnlyList<ChargePoint> Chargers(double distanceKm)
    {
        var latitudePerKm = 1 / 111.2;
        return new[] { 120d, 240, 360, 480, 600 }
            .Where(km => km < distanceKm - 1)
            .Select(km => new ChargePoint(
                $"charger-{km:0}",
                $"Charger {km:0}",
                52 + (km * latitudePerKm),
                5,
                150,
                true,
                "ccs",
                "test"))
            .ToList();
    }

    private static RouteCalibrationService Calibration(
        TestDatabase db,
        IOptions<PlanningOptions> options)
    {
        var weather = new TripWeatherRepository(db.Database);
        var backfill = new HistoricalWeatherBackfill(
            new HttpClient(),
            db.Trips,
            weather,
            options,
            NullLogger<HistoricalWeatherBackfill>.Instance);

        return new RouteCalibrationService(
            db.Settings,
            db.Trips,
            db.Energy,
            weather,
            backfill,
            options,
            NullLogger<RouteCalibrationService>.Instance);
    }

    private static RoutePlannerService Build(
        TestDatabase db,
        RoutePath path,
        IReadOnlyList<ChargePoint> chargers)
    {
        var options = Options.Create(new PlanningOptions
        {
            Provider = PlanningProviders.BRouter,
            ChargerCorridorKm = 5,
        });

        return new RoutePlannerService(
            new RoutingProviderRegistry([new FakeRouteProvider(path)], options),
            new FakeWeather(),
            new FakeChargers(chargers),
            Calibration(db, options),
            db.Analytics,
            db.EvSettings,
            db.Snapshots,
            options,
            NullLogger<RoutePlannerService>.Instance);
    }

    [Fact]
    public async Task A_long_route_gets_dc_stops_and_a_feasible_arrival()
    {
        await using var db = new TestDatabase();
        var vehicle = Vehicle();
        await db.Vehicles.UpsertAsync(vehicle);

        var service = Build(db, Route(700), Chargers(700));

        var plan = await service.PlanAsync(
            vehicle,
            new RoutePlanRequest(
                Origin: new GeoPoint(52, 5),
                Destination: new GeoPoint(58.3, 5),
                StartSocPercent: 90,
                ReserveSocPercent: 10));

        Assert.Equal(700, plan.DistanceKm, 0);
        Assert.NotEmpty(plan.Stops);
        Assert.True(plan.Feasible);
        Assert.True(plan.ArrivalSocPercent >= 10);
        Assert.True(plan.ChargingMinutes > 0);
        Assert.True(plan.TotalMinutes > plan.DurationMinutes);
        Assert.Equal("forecast", plan.Weather);
        Assert.Equal("provider", plan.Elevation);
        Assert.NotEmpty(plan.Geometry);
        Assert.All(plan.Stops, stop => Assert.True(stop.IsDc));
        Assert.Contains(plan.Warnings, warning => warning.Code == "charging_curve_default");
    }

    [Fact]
    public async Task A_short_route_needs_no_stops()
    {
        await using var db = new TestDatabase();
        var vehicle = Vehicle();
        await db.Vehicles.UpsertAsync(vehicle);

        var service = Build(db, Route(100), Chargers(100));

        var plan = await service.PlanAsync(
            vehicle,
            new RoutePlanRequest(
                Origin: new GeoPoint(52, 5),
                Destination: new GeoPoint(52.9, 5),
                StartSocPercent: 80,
                ReserveSocPercent: 10));

        Assert.Empty(plan.Stops);
        Assert.True(plan.Feasible);
        Assert.Equal(0, plan.ChargingMinutes);
        Assert.Equal(plan.DurationMinutes, plan.TotalMinutes, 1);
        Assert.Equal("estimated_from_reference", plan.Quality);
    }

    [Fact]
    public async Task Without_chargers_the_gap_is_reported()
    {
        await using var db = new TestDatabase();
        var vehicle = Vehicle();
        await db.Vehicles.UpsertAsync(vehicle);

        var service = Build(db, Route(700), []);

        var plan = await service.PlanAsync(
            vehicle,
            new RoutePlanRequest(
                Origin: new GeoPoint(52, 5),
                Destination: new GeoPoint(58.3, 5),
                StartSocPercent: 90,
                ReserveSocPercent: 10));

        Assert.Empty(plan.Stops);
        Assert.False(plan.Feasible);
        Assert.Contains(plan.Warnings, warning => warning.Code == "no_chargers_found");
    }

    [Fact]
    public async Task A_non_electric_vehicle_is_refused()
    {
        await using var db = new TestDatabase();
        var vehicle = Vehicle(electric: false);
        await db.Vehicles.UpsertAsync(vehicle);

        var service = Build(db, Route(50), []);

        var exception = await Assert.ThrowsAsync<PlanningException>(() => service.PlanAsync(
            vehicle,
            new RoutePlanRequest(
                Origin: new GeoPoint(52, 5),
                Destination: new GeoPoint(52.5, 5))));

        Assert.Equal("not_an_ev", exception.Code);
    }

    [Fact]
    public async Task A_disabled_planner_is_refused()
    {
        await using var db = new TestDatabase();
        var vehicle = Vehicle();
        await db.Vehicles.UpsertAsync(vehicle);

        var options = Options.Create(new PlanningOptions { Provider = PlanningProviders.Off });
        var service = new RoutePlannerService(
            new RoutingProviderRegistry([new FakeRouteProvider(Route(50))], options),
            new FakeWeather(),
            new FakeChargers([]),
            Calibration(db, options),
            db.Analytics,
            db.EvSettings,
            db.Snapshots,
            options,
            NullLogger<RoutePlannerService>.Instance);

        var exception = await Assert.ThrowsAsync<PlanningException>(() => service.PlanAsync(
            vehicle,
            new RoutePlanRequest(
                Origin: new GeoPoint(52, 5),
                Destination: new GeoPoint(52.5, 5))));

        Assert.Equal("planning_disabled", exception.Code);
    }
}

