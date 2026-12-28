using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services.Planning;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>The planner's consumption model: buckets, temperature, wind, elevation and the SOC walk.</summary>
public sealed class RouteEnergyModelTests
{
    private static readonly EvParameters Parameters = new(
        BatteryCapacityKwh: 64,
        PricePerKwh: 0.30,
        AcEfficiencyPercent: 90,
        DcEfficiencyPercent: 95,
        ReferenceKwhPer100Km: 18.3,
        ProfileName: "bz4x");

    private static RouteEnergyInputs Inputs(
        IReadOnlyList<EfficiencyBucket>? speedBuckets = null,
        IReadOnlyList<EfficiencyBucket>? temperatureBuckets = null,
        double startSoc = 80) => new(
            Parameters,
            speedBuckets ?? [],
            temperatureBuckets ?? [],
            startSoc);

    private static RoutePath Path(
        double distanceKm = 100,
        double durationMinutes = 60,
        double speedLimitKmh = 100,
        double climbM = 0,
        double descentM = 0,
        string? roadClass = "trunk",
        double? elevation = 10)
    {
        var segments = new List<RouteSegment>();
        var count = 10;
        for (var index = 0; index < count; index++)
        {
            segments.Add(new RouteSegment(
                distanceKm / count,
                durationMinutes / count,
                speedLimitKmh,
                roadClass,
                climbM / count,
                descentM / count,
                90,
                new GeoPoint(52 + (index * 0.001), 5, elevation)));
        }

        return new RoutePath(
            "test",
            "profile",
            distanceKm,
            durationMinutes,
            [new GeoPoint(52, 5, elevation), new GeoPoint(52.1, 5, elevation)],
            segments);
    }

    private static RouteWeatherSample Weather(double temperatureC, double windKmh, double windFromDeg) =>
        new(new GeoPoint(52, 5), 50, DateTimeOffset.UtcNow, temperatureC, windKmh, windFromDeg);

    [Fact]
    public void Measured_speed_buckets_are_used_as_anchors()
    {
        var buckets = new List<EfficiencyBucket>
        {
            new("50–80 km/h", 4, 200, 32),
            new("80–110 km/h", 6, 300, 60),
        };

        // 65 km/h -> 16 kWh/100 km, 95 km/h -> 20 kWh/100 km, 80 km/h halfway.
        Assert.Equal(16.0, RouteEnergyModel.ConsumptionAtSpeed(65, Inputs(buckets)), 1);
        Assert.Equal(20.0, RouteEnergyModel.ConsumptionAtSpeed(95, Inputs(buckets)), 1);
        Assert.Equal(18.0, RouteEnergyModel.ConsumptionAtSpeed(80, Inputs(buckets)), 1);
    }

    [Fact]
    public void Without_buckets_the_reference_curve_grows_with_speed()
    {
        var inputs = Inputs();

        var city = RouteEnergyModel.ConsumptionAtSpeed(40, inputs);
        var motorway = RouteEnergyModel.ConsumptionAtSpeed(120, inputs);

        Assert.Equal(18.3, RouteEnergyModel.ConsumptionAtSpeed(90, inputs), 1);
        Assert.True(city < motorway);
        Assert.InRange(motorway, 26, 28);
    }

    [Theory]
    [InlineData("< 30 km/h", 20)]
    [InlineData("30–50 km/h", 40)]
    [InlineData("50–80 km/h", 65)]
    [InlineData("80–110 km/h", 95)]
    [InlineData("≥ 110 km/h", 120)]
    public void Speed_labels_map_to_their_midpoint(string label, double expected)
    {
        Assert.Equal(expected, RouteEnergyModel.Midpoint(label, 10, 10), 1);
    }

    [Fact]
    public void Temperature_labels_map_to_a_representative_temperature()
    {
        Assert.Equal(-5, RouteEnergyModel.Midpoint("< 0 °C", 5, 5), 1);
        Assert.Equal(15, RouteEnergyModel.Midpoint("10–20 °C", 5, 5), 1);
        Assert.Equal(35, RouteEnergyModel.Midpoint("≥ 30 °C", 5, 5), 1);
    }

    [Fact]
    public void Temperature_factor_follows_the_documented_curve_without_buckets()
    {
        var inputs = Inputs();

        Assert.Equal(1.0, RouteEnergyModel.TemperatureFactor(20, inputs), 2);
        Assert.Equal(1.5, RouteEnergyModel.TemperatureFactor(0, inputs), 2);
        Assert.Equal(1.25, RouteEnergyModel.TemperatureFactor(10, inputs), 2);
        Assert.Equal(1.15, RouteEnergyModel.TemperatureFactor(35, inputs), 2);
        Assert.Equal(1.0, RouteEnergyModel.TemperatureFactor(null, inputs), 2);
    }

    [Fact]
    public void Measured_temperature_buckets_override_the_curve()
    {
        var buckets = new List<EfficiencyBucket>
        {
            new("< 0 °C", 2, 50, 15),
            new("20–30 °C", 5, 150, 30),
        };

        var inputs = Inputs(temperatureBuckets: buckets);

        // Weighted average 90 kWh / 200 km = 22.5 kWh/100 km:
        // -5 °C -> 30/22.5 = 1.33x, 25 °C -> 20/22.5 = 0.89x.
        Assert.Equal(1.33, RouteEnergyModel.TemperatureFactor(-5, inputs), 2);
        Assert.Equal(0.89, RouteEnergyModel.TemperatureFactor(25, inputs), 2);
    }

    [Fact]
    public void Headwind_raises_and_tailwind_lowers_the_consumption()
    {
        var inputs = Inputs();

        var calm = RouteEnergyModel.WindFactor(100, null, 90, 18.3, 0.75);
        var headwind = RouteEnergyModel.WindFactor(
            100,
            Weather(20, 30, 90),
            90,
            18.3,
            0.75);
        var tailwind = RouteEnergyModel.WindFactor(
            100,
            Weather(20, 30, 270),
            90,
            18.3,
            0.75);

        Assert.Equal(1.0, calm);
        Assert.InRange(headwind, 1.10, 1.45);
        Assert.InRange(tailwind, 0.70, 0.95);
    }

    [Fact]
    public void The_headwind_component_follows_the_wind_direction()
    {
        Assert.Equal(40, RouteEnergyModel.HeadwindKmh(40, 0, 0), 1);
        Assert.Equal(-40, RouteEnergyModel.HeadwindKmh(40, 0, 180), 1);
        Assert.Equal(0, RouteEnergyModel.HeadwindKmh(40, 90, 0), 1);
        Assert.Equal(0, RouteEnergyModel.HeadwindKmh(null, null, 0));
    }

    [Fact]
    public void Climbing_costs_energy_and_the_descent_gives_only_part_back()
    {
        var up = RouteEnergyModel.ElevationKwh(100, 0, 1950);
        var down = RouteEnergyModel.ElevationKwh(0, 100, 1950);

        Assert.InRange(up, 0.50, 0.60);
        Assert.InRange(down, -0.32, -0.27);
        Assert.True(up + down > 0);
    }

    [Fact]
    public void A_flat_route_at_reference_speed_matches_the_measured_consumption()
    {
        var outcome = RouteEnergyModel.Calculate(
            Path(distanceKm: 90, durationMinutes: 60),
            [],
            Inputs(),
            reserveSocPercent: 10);

        Assert.InRange(outcome.EnergyKwh, 16.5, 17.2);
        Assert.InRange(outcome.ArrivalSocPercent, 53, 54.5);
        Assert.Equal("estimated_from_reference", outcome.Quality);
        Assert.Contains(outcome.Warnings, warning => warning.Code == "estimated_from_reference");
        Assert.Equal(10, outcome.Legs.Count);
    }

    [Fact]
    public void The_soc_walk_and_the_legs_add_up_to_the_total()
    {
        var outcome = RouteEnergyModel.Calculate(Path(), [], Inputs(startSoc: 60), reserveSocPercent: 10);

        Assert.Equal(60, outcome.Legs[0].SocStart, 1);
        Assert.Equal(outcome.ArrivalSocPercent, outcome.Legs[^1].SocEnd, 1);
        Assert.Equal(outcome.EnergyKwh, outcome.Legs.Sum(leg => leg.EnergyKwh), 1);
        Assert.Equal(100, outcome.Legs[^1].ToKm, 1);
    }

    [Fact]
    public void A_reserve_breach_is_reported_with_the_distance()
    {
        var outcome = RouteEnergyModel.Calculate(
            Path(distanceKm: 400, durationMinutes: 240),
            [],
            Inputs(startSoc: 45),
            reserveSocPercent: 10);

        var warning = Assert.Single(outcome.Warnings, w => w.Code == "reserve_breached");
        Assert.Contains("km", warning.Message, StringComparison.Ordinal);
        Assert.True(outcome.ArrivalSocPercent < 10);
    }

    [Fact]
    public void Wind_changes_the_prediction_for_the_same_route()
    {
        var path = Path(distanceKm: 120, durationMinutes: 72);
        var headwind = RouteEnergyModel.Calculate(path, [Weather(15, 35, 90)], Inputs(), 10);
        var tailwind = RouteEnergyModel.Calculate(path, [Weather(15, 35, 270)], Inputs(), 10);

        Assert.True(headwind.EnergyKwh > tailwind.EnergyKwh * 1.15);
        Assert.All(headwind.Legs, leg => Assert.True(leg.HeadwindKmh > 0));
        Assert.All(tailwind.Legs, leg => Assert.True(leg.HeadwindKmh < 0));
    }

    [Fact]
    public void Climate_control_adds_energy_per_hour()
    {
        var path = Path(distanceKm: 100, durationMinutes: 60);

        var off = RouteEnergyModel.Calculate(path, [], Inputs(), 10);
        var on = RouteEnergyModel.Calculate(
            path,
            [],
            Inputs() with { ClimateOn = true },
            10);

        Assert.InRange(on.EnergyKwh - off.EnergyKwh, 0.9, 1.1);
    }

    [Fact]
    public void The_style_factor_scales_the_driving_part()
    {
        var path = Path();

        var eco = RouteEnergyModel.Calculate(path, [], Inputs() with { StyleFactor = 0.9 }, 10);
        var sporty = RouteEnergyModel.Calculate(path, [], Inputs() with { StyleFactor = 1.2 }, 10);

        Assert.True(sporty.EnergyKwh > eco.EnergyKwh * 1.25);
    }
}

