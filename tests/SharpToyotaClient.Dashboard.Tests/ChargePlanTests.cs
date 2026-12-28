using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services.Planning;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Charging curves, stop selection, the corridor filter and the station parsers (offline).</summary>
public sealed class ChargePlanTests
{
    private static readonly ChargeContext Context = new(
        BatteryCapacityKwh: 64,
        StartSocPercent: 90,
        ReserveSocPercent: 10,
        MaxDcPowerKw: 150,
        MaxAcPowerKw: 11,
        MinDcKw: 50,
        Curve: ChargeCurve.Default);

    private static RoutePath Route(double distanceKm = 100, double kwhPer100Km = 18)
    {
        var segments = new List<RouteSegment>();
        var steps = 10;
        for (var index = 0; index < steps; index++)
        {
            segments.Add(new RouteSegment(
                distanceKm / steps,
                distanceKm / steps,
                null,
                null,
                0,
                0,
                90,
                new GeoPoint(52, 5 + (index * 0.001))));
        }

        var geometry = Enumerable
            .Range(0, 101)
            .Select(index => new GeoPoint(52, 5 + (index * 0.002)))
            .ToList();

        return new RoutePath(
            "test",
            "profile",
            distanceKm,
            distanceKm,
            geometry,
            segments);
    }

    private static IReadOnlyList<RouteEnergySegment> Segments(double distanceKm, double kwhPer100Km)
    {
        var steps = (int)Math.Ceiling(distanceKm / 10);
        var perStep = distanceKm / steps;
        var result = new List<RouteEnergySegment>(steps);
        for (var index = 0; index < steps; index++)
        {
            result.Add(new RouteEnergySegment(
                index * perStep,
                (index + 1) * perStep,
                perStep * kwhPer100Km / 100,
                perStep));
        }

        return result;
    }

    private static ChargePoint Charger(double km, double power = 150, bool dc = true, string? id = null) =>
        new ChargePoint(
            id ?? $"station-{km:0}",
            $"Charger {km:0}",
            52,
            5,
            power,
            dc,
            dc ? "ccs" : "type2",
            "test")
        {
            AlongKm = km,
            OffsetKm = 0.5,
        };

    [Fact]
    public void The_default_curve_charges_10_to_80_in_about_twenty_minutes()
    {
        var minutes = ChargeCurveModel.MinutesToCharge(10, 80, 64, 150);
        var top = ChargeCurveModel.MinutesToCharge(80, 90, 64, 150);

        Assert.InRange(minutes, 18, 25);
        Assert.InRange(top, 5, 10);
        Assert.Equal(0, ChargeCurveModel.MinutesToCharge(50, 50, 64, 150));
    }

    [Fact]
    public void Charging_stops_at_the_taper_limit_and_at_90_percent()
    {
        var toHundred = ChargeCurveModel.MinutesToCharge(10, 100, 64, 150);
        var toNinety = ChargeCurveModel.MinutesToCharge(10, 90, 64, 150);

        Assert.Equal(toNinety, toHundred);
    }

    [Fact]
    public void A_flat_curve_is_pure_power_arithmetic()
    {
        var flat = new ChargeCurve([(0, 1.0), (100, 1.0)], "test");

        // 70% of 64 kWh at 150 kW = 17.9 minutes.
        var minutes = ChargeCurveModel.MinutesToCharge(10, 80, 64, 150, flat);

        Assert.InRange(minutes, 17.5, 18.5);
    }

    [Fact]
    public void A_measured_curve_is_normalised_to_the_car_maximum()
    {
        var start = DateTimeOffset.UtcNow;
        var points = new List<ChargingCurvePoint>
        {
            new(start, 10, 140),
            new(start.AddMinutes(5), 30, 150),
            new(start.AddMinutes(12), 50, 120),
            new(start.AddMinutes(20), 70, 80),
        };

        var curve = ChargeCurve.FromMeasured(points, 150);

        Assert.True(curve.IsMeasured);
        Assert.Equal(4, curve.Points.Count);
        Assert.Equal(1.0, curve.PowerFractionAt(30), 2);
        Assert.Equal(0.53, curve.PowerFractionAt(70), 2);
        Assert.Same(ChargeCurve.Default, ChargeCurve.FromMeasured([], 150));
    }

    [Fact]
    public void A_route_that_fits_needs_no_stops()
    {
        var plan = ChargeStopPlanner.Plan(Segments(100, 18), [Charger(50)], Context);

        Assert.Empty(plan.Stops);
        Assert.Equal(0, plan.ChargingMinutes);
        Assert.Equal(61.9, plan.ArrivalSocPercent, 1);
    }

    [Fact]
    public void A_long_route_gets_dc_stops_and_ends_above_the_reserve()
    {
        var candidates = new[]
        {
            Charger(80),
            Charger(150),
            Charger(250),
            Charger(350),
            Charger(450),
            Charger(560),
            Charger(650),
        };

        var plan = ChargeStopPlanner.Plan(Segments(700, 18), candidates, Context);

        Assert.NotEmpty(plan.Stops);
        Assert.All(plan.Stops, stop => Assert.True(stop.IsDc));
        Assert.All(plan.Stops, stop => Assert.True(stop.PowerKw >= Context.MinDcKw));
        Assert.True(plan.ArrivalSocPercent >= Context.ReserveSocPercent);
        Assert.True(plan.ChargingMinutes > 0);
        Assert.DoesNotContain(plan.Warnings, warning => warning.Code == "charging_gap");
        Assert.Equal(plan.Stops.Count, plan.Stops.Select(stop => stop.Index).Distinct().Count());
        Assert.Equal(plan.Stops.Count, plan.Stops.OrderBy(stop => stop.Km).Select(stop => stop.Km).Distinct().Count());
    }

    [Fact]
    public void A_route_without_chargers_reports_a_gap()
    {
        var plan = ChargeStopPlanner.Plan(Segments(700, 18), [], Context);

        Assert.Empty(plan.Stops);
        Assert.Contains(plan.Warnings, warning => warning.Code == "charging_gap");
        Assert.True(plan.ArrivalSocPercent < Context.ReserveSocPercent);
    }

    [Fact]
    public void Only_ac_chargers_are_used_but_labelled()
    {
        var candidates = new[] { Charger(120, 22, dc: false), Charger(240, 22, dc: false), Charger(360, 22, dc: false) };

        var plan = ChargeStopPlanner.Plan(Segments(700, 18), candidates, Context);

        Assert.NotEmpty(plan.Stops);
        Assert.All(plan.Stops, stop => Assert.False(stop.IsDc));
        Assert.All(plan.Stops, stop => Assert.True(stop.PowerKw <= Context.MaxAcPowerKw));
        Assert.Contains(plan.Warnings, warning => warning.Code == "ac_charging");
    }

    [Fact]
    public void The_corridor_filter_keeps_points_near_the_route_and_orders_them()
    {
        var route = Route(distanceKm: 14);
        var near = new ChargePoint("near", "Near", 52.0005, 5.1, 150, true, "ccs", "osm");
        var far = new ChargePoint("far", "Far", 52.0, 5.5, 150, true, "ccs", "osm");
        var early = new ChargePoint("early", "Early", 52.0, 5.02, 150, true, "ccs", "osm");

        var aligned = ChargePointMatcher.Align([far, near, early], route, corridorKm: 3);

        Assert.Equal(2, aligned.Count);
        Assert.Equal("early", aligned[0].Id);
        Assert.Equal("near", aligned[1].Id);
        Assert.True(aligned[1].AlongKm > aligned[0].AlongKm);
        Assert.All(aligned, point => Assert.True(point.OffsetKm < 1));
    }

    [Fact]
    public void Overpass_stations_are_parsed_with_connectors_and_power()
    {
        const string json = """
            {"elements":[
              {"type":"node","id":1,"lat":52.1,"lon":5.1,
               "tags":{"amenity":"charging_station","name":"Fastned A1","socket:ccs":"yes","maxpower":"150 kW"}},
              {"type":"way","id":2,"center":{"lat":52.2,"lon":5.2},
               "tags":{"amenity":"charging_station","operator":"Vattenfall","socket:type2":"2","maxpower":"22"}},
              {"type":"node","id":3,"lat":52.3,"lon":5.3,"tags":{"amenity":"charging_station"}}
            ]}
            """;

        var stations = OverpassChargePointSource.Parse(json);

        Assert.Equal(3, stations.Count);
        Assert.True(stations[0].IsDc);
        Assert.Equal(150, stations[0].PowerKw);
        Assert.Equal("ccs", stations[0].Connector);
        Assert.Equal("Fastned A1", stations[0].Name);
        Assert.False(stations[1].IsDc);
        Assert.Equal(22, stations[1].PowerKw);
        Assert.False(stations[2].IsDc);
        Assert.Equal(11, stations[2].PowerKw);
        Assert.Equal("Vattenfall", stations[1].Name);
    }

    [Fact]
    public void Open_charge_map_stations_are_parsed_with_dc_power()
    {
        const string json = """
            [
              {"ID":10,"AddressInfo":{"Title":"Ionity","Latitude":52.1,"Longitude":5.1},
               "Connections":[
                 {"PowerKW":350,"ConnectionType":{"Title":"CCS (Type 2)"}},
                 {"PowerKW":22,"ConnectionType":{"Title":"Type 2 (Socket Only)"}}]},
              {"ID":11,"AddressInfo":{"Title":"Hotel","Latitude":52.2,"Longitude":5.2},
               "Connections":[{"PowerKW":11,"ConnectionType":{"Title":"Type 2 (Socket Only)"}}]}
            ]
            """;

        var stations = OpenChargeMapSource.Parse(json);

        Assert.Equal(2, stations.Count);
        Assert.True(stations[0].IsDc);
        Assert.Equal(350, stations[0].PowerKw);
        Assert.False(stations[1].IsDc);
        Assert.Equal(11, stations[1].PowerKw);
        Assert.StartsWith("ocm/", stations[0].Id, StringComparison.Ordinal);
    }

    [Fact]
    public void Power_tags_in_any_shape_are_understood()
    {
        Assert.Equal(150, OverpassChargePointSource.ParsePower("150 kW"));
        Assert.Equal(22, OverpassChargePointSource.ParsePower("22"));
        Assert.Equal(50, OverpassChargePointSource.ParsePower("50kW"));
        Assert.Null(OverpassChargePointSource.ParsePower("unknown"));
    }
}

