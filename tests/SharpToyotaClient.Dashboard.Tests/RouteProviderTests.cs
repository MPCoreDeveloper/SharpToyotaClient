using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Services.Planning;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>The routing providers, their request builders and their response parsers (offline).</summary>
public sealed class RouteProviderTests
{
    private const string BRouterResponse = """
        {
          "type": "FeatureCollection",
          "features": [
            {
              "type": "Feature",
              "properties": {
                "creator": "BRouter-1.7.11-beta",
                "track-length": "8000",
                "total-time": "480",
                "messages": [
                  ["Longitude","Latitude","Elevation","Distance","CostPerKm","ElevCost","TurnCost","NodeCost","InitialCost","WayTags","NodeTags","Time","Energy"],
                  ["-1363635","53719801","10","4000","2000","0","0","0","0","reversedirection=yes highway=motorway maxspeed=100","estimated_crossing_class=4","200","0"],
                  ["-1350000","53700000","35","4000","2000","0","0","0","0","highway=primary maxspeed=80","estimated_crossing_class=4","480","0"]
                ]
              },
              "geometry": {
                "type": "LineString",
                "coordinates": [[-1.363635,53.719801,10],[-1.350000,53.700000,35]]
              }
            }
          ]
        }
        """;

    private const string OpenRouteServiceResponse = """
        {
          "type": "FeatureCollection",
          "features": [
            {
              "type": "Feature",
              "properties": {
                "summary": { "distance": 12000.0, "duration": 720.0 },
                "segments": [ { "distance": 12000.0, "duration": 720.0 } ]
              },
              "geometry": {
                "type": "LineString",
                "coordinates": [[5.1214,52.0907,4.0],[5.2000,52.1500,12.0],[5.3000,52.2000,30.0]]
              }
            }
          ]
        }
        """;

    [Fact]
    public void A_request_without_two_positions_is_rejected()
    {
        var exception = Assert.Throws<PlanningException>(() =>
            RoutePlannerService.Validate(new RoutePlanRequest(Origin: new GeoPoint(52, 5))));

        Assert.Equal("invalid_request", exception.Code);
    }

    [Fact]
    public void Equal_coordinates_and_invalid_values_are_rejected()
    {
        var same = Assert.Throws<PlanningException>(() => RoutePlannerService.Validate(new RoutePlanRequest(
            Origin: new GeoPoint(52, 5),
            Destination: new GeoPoint(52, 5))));
        Assert.Contains("same position", same.Message, StringComparison.OrdinalIgnoreCase);

        var invalid = Assert.Throws<PlanningException>(() => RoutePlannerService.Validate(new RoutePlanRequest(
            Origin: new GeoPoint(52, 5),
            Destination: new GeoPoint(120, 5))));
        Assert.Contains("WGS84", invalid.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Too_many_waypoints_or_an_unknown_provider_are_rejected()
    {
        var waypoints = Enumerable.Range(0, 6).Select(index => new GeoPoint(52 + (index * 0.01), 5)).ToList();

        var tooMany = Assert.Throws<PlanningException>(() => RoutePlannerService.Validate(new RoutePlanRequest(
            Origin: new GeoPoint(52, 5),
            Destination: new GeoPoint(53, 6),
            Waypoints: waypoints)));
        Assert.Contains("waypoints", tooMany.Message, StringComparison.OrdinalIgnoreCase);

        var unknown = Assert.Throws<PlanningException>(() => RoutePlannerService.Validate(new RoutePlanRequest(
            Origin: new GeoPoint(52, 5),
            Destination: new GeoPoint(53, 6),
            Provider: "nonsense")));
        Assert.Contains("nonsense", unknown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_valid_request_passes_validation()
    {
        RoutePlannerService.Validate(new RoutePlanRequest(
            Origin: new GeoPoint(52.0907, 5.1214),
            Destination: new GeoPoint(52.3702, 4.8952),
            Waypoints: [new GeoPoint(52.2215, 5.1762)]));
    }

    private static IOptions<PlanningOptions> Options(string? baseUrl = null, string? apiKey = null) =>
        Microsoft.Extensions.Options.Options.Create(new PlanningOptions
        {
            BaseUrl = baseUrl ?? string.Empty,
            ApiKey = apiKey ?? string.Empty,
        });

    private static BRouterRouteProvider BRouter(IOptions<PlanningOptions>? options = null) =>
        new(new HttpClient(), options ?? Options());

    private static OpenRouteServiceProvider Ors(IOptions<PlanningOptions>? options = null) =>
        new(new HttpClient(), options ?? Options(apiKey: "test-key"));

    [Fact]
    public void BRouter_reads_distance_duration_and_the_message_rows()
    {
        var path = BRouter().Parse(BRouterResponse);

        Assert.Equal("brouter", path.Provider);
        Assert.Equal(8, path.DistanceKm, 1);
        Assert.Equal(8, path.DurationMinutes, 1);
        Assert.Equal(2, path.Segments.Count);

        var first = path.Segments[0];
        Assert.Equal(4, first.DistanceKm, 1);
        Assert.Equal(100, first.SpeedLimitKmh);
        Assert.Equal("motorway", first.RoadClass);
        Assert.Equal(3.3, first.DurationMinutes, 1);
        Assert.Equal(53.719801, first.Start.Latitude, 4);
        Assert.Equal(-1.363635, first.Start.Longitude, 4);
    }

    [Fact]
    public void BRouter_derives_the_climb_and_bearing_from_the_rows()
    {
        var path = BRouter().Parse(BRouterResponse);
        var second = path.Segments[1];

        Assert.Equal(25, second.ClimbM, 1);
        Assert.Equal(0, second.DescentM, 1);
        Assert.InRange(second.BearingDeg, 150, 170);
        Assert.Equal(80, second.SpeedLimitKmh);
        Assert.Equal("primary", second.RoadClass);
    }

    [Fact]
    public void BRouter_scales_per_way_times_to_the_reported_total()
    {
        var path = BRouter().Parse(BRouterResponse);

        Assert.Equal(8, path.Segments.Sum(segment => segment.DurationMinutes), 1);
        Assert.Equal(8, path.Segments.Sum(segment => segment.DistanceKm), 1);
    }

    [Fact]
    public void BRouter_builds_the_documented_uri()
    {
        var uri = BRouter(Options(baseUrl: "http://brouter:17777")).BuildUri(
        [
            new GeoPoint(52.0907, 5.1214),
            new GeoPoint(52.3702, 4.8952),
        ]);

        Assert.StartsWith("http://brouter:17777/brouter?", uri.ToString(), StringComparison.Ordinal);
        Assert.Contains("profile=car-eco", uri.ToString(), StringComparison.Ordinal);
        Assert.Contains("format=geojson", uri.ToString(), StringComparison.Ordinal);
        Assert.Contains("5.1214%2C52.0907", uri.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void BRouter_throws_when_the_response_has_no_route()
    {
        var exception = Assert.Throws<RoutingException>(() =>
            BRouter().Parse("""{"type":"FeatureCollection","features":[]}"""));

        Assert.Contains("no route", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OpenRouteService_needs_a_key_and_builds_the_documented_request()
    {
        var withoutKey = Ors(Options());
        var withKey = Ors();

        Assert.False(withoutKey.IsConfigured);
        Assert.True(withKey.IsConfigured);
        Assert.EndsWith("/v2/directions/driving-car/geojson", withKey.BuildUri().ToString(), StringComparison.Ordinal);
        Assert.Equal(
            """{"coordinates":[[5.1214,52.0907],[4.8952,52.3702]],"elevation":true,"instructions":false}""",
            OpenRouteServiceProvider.BuildBody([new GeoPoint(52.0907, 5.1214), new GeoPoint(52.3702, 4.8952)]));
    }

    [Fact]
    public void OpenRouteService_reads_the_summary_and_the_geometry()
    {
        var path = Ors().Parse(OpenRouteServiceResponse);

        Assert.Equal("openrouteservice", path.Provider);
        Assert.Equal(12, path.DistanceKm, 1);
        Assert.Equal(12, path.DurationMinutes, 1);
        Assert.Equal(2, path.Segments.Count);
        Assert.True(path.HasElevation);
        Assert.Null(path.Segments[0].SpeedLimitKmh);
        Assert.Equal(8, path.Segments[0].ClimbM, 1);
        Assert.Equal(18, path.Segments[1].ClimbM, 1);
        Assert.Equal(12, path.Segments.Sum(segment => segment.DistanceKm), 1);
    }

    [Fact]
    public void OpenRouteService_throws_without_a_summary()
    {
        Assert.Throws<RoutingException>(() => Ors().Parse("""
            {"type":"FeatureCollection","features":[{"type":"Feature","properties":{},"geometry":{"coordinates":[]}}]}
            """));
    }

    [Fact]
    public void The_route_forecast_sends_rounded_coordinates_for_every_point()
    {
        var source = new OpenMeteoRouteWeather(new HttpClient(), Options());
        var uri = source.BuildUri(
        [
            new GeoPoint(52.09074, 5.12141),
            new GeoPoint(52.37023, 4.89516),
        ]).ToString();

        Assert.StartsWith("https://api.open-meteo.com/v1/forecast?", uri, StringComparison.Ordinal);
        Assert.Contains("latitude=52.09,52.37", uri, StringComparison.Ordinal);
        Assert.Contains("longitude=5.12,4.9", uri, StringComparison.Ordinal);
        Assert.Contains("wind_speed_unit=kmh", uri, StringComparison.Ordinal);
        Assert.Contains("timezone=UTC", uri, StringComparison.Ordinal);
        Assert.Contains("forecast_days=16", uri, StringComparison.Ordinal);
    }

    [Fact]
    public void The_route_forecast_parses_single_and_multiple_locations()
    {
        const string single = """
            {"hourly":{"time":["2026-12-28T08:00","2026-12-28T09:00"],
                       "temperature_2m":[4.5,6.0],
                       "wind_speed_10m":[18.0,22.0],
                       "wind_direction_10m":[225,230]}}
            """;

        var one = Assert.Single(OpenMeteoRouteWeather.Parse(single));
        Assert.Equal(2, one.Times.Count);
        Assert.Equal(6.0, one.TemperatureC[1]);
        Assert.Equal(22.0, one.WindSpeedKmh[1]);
        Assert.Equal(230, one.WindFromDeg[1]);
        Assert.Equal(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero), one.Times[1]);

        var many = OpenMeteoRouteWeather.Parse($"[{single},{single}]");
        Assert.Equal(2, many.Count);
    }

    [Fact]
    public void The_route_forecast_tolerates_a_block_without_hourly_data()
    {
        var forecast = Assert.Single(OpenMeteoRouteWeather.Parse("""{"latitude":52.09}"""));

        Assert.Empty(forecast.Times);
        Assert.Empty(forecast.TemperatureC);
    }

    [Fact]
    public void Provider_names_are_normalised_and_unknown_values_are_rejected()
    {
        Assert.Equal(PlanningProviders.BRouter, PlanningProviders.Normalize("BRouter"));
        Assert.Equal(PlanningProviders.OpenRouteService, PlanningProviders.Normalize("ors"));
        Assert.Null(PlanningProviders.Normalize("off"));
        Assert.Null(PlanningProviders.Normalize("nonsense"));
        Assert.False(PlanningProviders.IsKnown("nonsense"));
        Assert.True(PlanningProviders.RequiresApiKey("openrouteservice"));
    }

    [Fact]
    public void Providers_report_the_configured_profile_and_availability()
    {
        var registry = new RoutingProviderRegistry(
            [BRouter(), Ors(Options(apiKey: "k"))],
            Options());

        Assert.Equal("brouter", registry.ActiveKey);
        Assert.NotNull(registry.Resolve(null));
        Assert.Equal(2, registry.Status().Count);
        Assert.Equal(2, registry.Status().Count(status => status.Configured));
    }

    [Fact]
    public void A_disabled_planner_resolves_to_nothing()
    {
        var registry = new RoutingProviderRegistry(
            [BRouter()],
            Microsoft.Extensions.Options.Options.Create(new PlanningOptions { Provider = "off" }));

        Assert.Null(registry.ActiveKey);
        Assert.Null(registry.Resolve(null));
    }
}

