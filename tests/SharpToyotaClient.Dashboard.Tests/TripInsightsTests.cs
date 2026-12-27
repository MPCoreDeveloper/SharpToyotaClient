using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Recurring-route grouping ("compare trips") and the service reminder estimate.</summary>
public sealed class TripInsightsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Groups_trips_with_matching_endpoints()
    {
        var trips = new[]
        {
            Trip("a", Now.AddDays(-6), 52.0900, 5.1200, 52.2200, 4.9500, 23, 38, 1.15),
            Trip("b", Now.AddDays(-3), 52.0903, 5.1202, 52.2202, 4.9503, 24, 40, 1.20),
            Trip("c", Now.AddDays(-1), 51.5000, 4.4000, 51.9000, 4.2000, 60, 70, 3.60),
            Trip("d", Now.AddDays(-2), 51.5004, 4.4002, 51.9003, 4.2001, 62, 74, 3.72),
            Trip("e", Now.AddDays(-4), 52.1000, 5.2000, 52.2300, 4.9600, 25, 40, 1.25),
        };

        var routes = TripInsights.FindRecurringRoutes(trips);

        Assert.Equal(2, routes.Count);

        // Both groups have two trips; the most recently driven route comes first.
        var latest = routes[0];
        Assert.Equal(2, latest.TripCount);
        Assert.Equal(61, latest.AverageDistanceKm, 1);
        Assert.Equal(72, latest.AverageDurationMinutes);
        Assert.Equal(6.0, latest.AverageKwhPer100Km!.Value, 1);
        Assert.Equal(Now.AddDays(-1), latest.LastStartedUtc);
        Assert.Equal(122, latest.TotalDistanceKm, 1);

        var earlier = routes[1];
        Assert.Equal(2, earlier.TripCount);
        Assert.Equal(23.5, earlier.AverageDistanceKm, 1);
    }

    [Fact]
    public void Ignores_trips_without_endpoints()
    {
        var trips = new[]
        {
            Trip("a", Now.AddDays(-2), null, null, null, null, 10, 20, null),
            Trip("b", Now.AddDays(-1), null, null, null, null, 10, 20, null),
        };

        Assert.Empty(TripInsights.FindRecurringRoutes(trips));
    }

    [Fact]
    public void A_route_driven_once_is_not_recurring()
    {
        var trips = new[] { Trip("a", Now, 52.09, 5.12, 52.22, 4.95, 23, 38, 1.15) };

        Assert.Empty(TripInsights.FindRecurringRoutes(trips));
    }

    [Fact]
    public void Marks_round_trips()
    {
        var trips = new[]
        {
            Trip("a", Now.AddDays(-2), 52.0900, 5.1200, 52.0902, 5.1201, 5, 15, 0.4),
            Trip("b", Now.AddDays(-1), 52.0901, 5.1202, 52.0903, 5.1200, 4, 12, 0.3),
        };

        var route = Assert.Single(TripInsights.FindRecurringRoutes(trips));
        Assert.True(route.IsRoundTrip);
    }

    [Fact]
    public void EstimateService_projects_the_next_interval()
    {
        var estimate = TripInsights.EstimateService(
            odometerKm: 14_900,
            earlierOdometerKm: 12_000,
            earlierUtc: Now.AddDays(-20),
            now: Now,
            intervalKm: 15_000);

        Assert.NotNull(estimate);
        Assert.Equal(100, estimate.KmUntilDue, 1);
        Assert.Equal(145, estimate.AverageKmPerDay!.Value, 1);
        Assert.Equal(1, estimate.DaysUntilDue);
        Assert.Equal(Now.AddDays(1), estimate.DueUtc);
    }

    [Fact]
    public void EstimateService_without_history_has_no_date()
    {
        var estimate = TripInsights.EstimateService(odometerKm: 14_900, earlierOdometerKm: null, earlierUtc: null, now: Now);

        Assert.NotNull(estimate);
        Assert.Equal(100, estimate.KmUntilDue, 1);
        Assert.Null(estimate.AverageKmPerDay);
        Assert.Null(estimate.DueUtc);
    }

    [Fact]
    public void EstimateService_needs_an_odometer_reading()
    {
        Assert.Null(TripInsights.EstimateService(null, null, null, Now));
        Assert.Null(TripInsights.EstimateService(0, null, null, Now));
    }

    private static TripRecord Trip(
        string id,
        DateTimeOffset started,
        double? startLat,
        double? startLon,
        double? endLat,
        double? endLon,
        double distanceKm,
        int durationMinutes,
        double? energyKwh) => new()
        {
            TripId = id,
            Vin = "VIN1",
            StartedUtc = started,
            EndedUtc = started.AddMinutes(durationMinutes),
            DistanceKm = distanceKm,
            DurationMinutes = durationMinutes,
            EnergyKwh = energyKwh,
            StartLat = startLat,
            StartLon = startLon,
            EndLat = endLat,
            EndLon = endLon,
            SyncedUtc = Now,
        };
}
