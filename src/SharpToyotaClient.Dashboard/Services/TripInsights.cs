using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>A route the vehicle drives repeatedly, with the averages of the trips on it.</summary>
/// <param name="StartLat">Latitude of the start point of the first trip in the group.</param>
/// <param name="StartLon">Longitude of the start point of the first trip in the group.</param>
/// <param name="EndLat">Latitude of the end point of the first trip in the group.</param>
/// <param name="EndLon">Longitude of the end point of the first trip in the group.</param>
/// <param name="IsRoundTrip">True when start and end are within the grouping radius of each other.</param>
/// <param name="TripCount">Number of trips on this route.</param>
/// <param name="TotalDistanceKm">Sum of the distances of those trips.</param>
/// <param name="AverageDistanceKm">Average trip distance.</param>
/// <param name="AverageDurationMinutes">Average trip duration.</param>
/// <param name="AverageSpeedKmh">Average of the reported average speeds, when the API supplies them.</param>
/// <param name="AverageKwhPer100Km">Energy consumption over the grouped trips, when trip energy is known.</param>
/// <param name="FirstStartedUtc">Oldest trip on the route.</param>
/// <param name="LastStartedUtc">Most recent trip on the route.</param>
public sealed record RecurringRoute(
    double StartLat,
    double StartLon,
    double EndLat,
    double EndLon,
    bool IsRoundTrip,
    int TripCount,
    double TotalDistanceKm,
    double AverageDistanceKm,
    int AverageDurationMinutes,
    double? AverageSpeedKmh,
    double? AverageKwhPer100Km,
    DateTimeOffset FirstStartedUtc,
    DateTimeOffset LastStartedUtc);

/// <summary>Estimated distance and date of the next scheduled service.</summary>
/// <param name="IntervalKm">Service interval the estimate is based on.</param>
/// <param name="OdometerKm">Latest odometer reading.</param>
/// <param name="KmUntilDue">Kilometres left until the next interval boundary.</param>
/// <param name="AverageKmPerDay">Observed average distance per day, when there is enough history.</param>
/// <param name="DaysUntilDue">Estimated number of days until the next service.</param>
/// <param name="DueUtc">Estimated date of the next service.</param>
public sealed record ServiceEstimate(
    double IntervalKm,
    double OdometerKm,
    double KmUntilDue,
    double? AverageKmPerDay,
    int? DaysUntilDue,
    DateTimeOffset? DueUtc);

/// <summary>
/// Derived insights over stored trips and odometer readings: recurring routes ("compare trips")
/// and the service reminder. Pure functions, so they can be unit tested without a database.
/// </summary>
public static class TripInsights
{
    /// <summary>Default service interval (km) used by the service reminder.</summary>
    public const double DefaultServiceIntervalKm = 15_000;

    /// <summary>Default distance (km) within which two trip endpoints count as the same place.</summary>
    public const double DefaultRadiusKm = 0.5;

    /// <summary>Default number of trips before a route is reported as recurring.</summary>
    public const int DefaultMinTrips = 2;

    /// <summary>
    /// Groups trips whose start and end points are within <paramref name="radiusKm"/> of each other and
    /// returns the groups driven at least <paramref name="minTrips"/> times, busiest route first.
    /// </summary>
    public static IReadOnlyList<RecurringRoute> FindRecurringRoutes(
        IEnumerable<TripRecord> trips,
        double radiusKm = DefaultRadiusKm,
        int minTrips = DefaultMinTrips)
    {
        ArgumentNullException.ThrowIfNull(trips);

        var radius = Math.Max(radiusKm, 0.05);
        var minimum = Math.Max(minTrips, 2);

        var clusters = new List<List<TripRecord>>();
        foreach (var trip in trips.Where(HasEndpoints).OrderBy(trip => trip.StartedUtc))
        {
            var reference = clusters.Find(cluster => IsSameRoute(cluster[0], trip, radius));
            if (reference is null)
            {
                clusters.Add([trip]);
            }
            else
            {
                reference.Add(trip);
            }
        }

        return clusters
            .Where(cluster => cluster.Count >= minimum)
            .Select(cluster => BuildRoute(cluster, radius))
            .OrderByDescending(route => route.TripCount)
            .ThenByDescending(route => route.LastStartedUtc)
            .ToList();
    }

    /// <summary>
    /// Estimates when the next service is due from the latest odometer reading and the observed
    /// daily distance. Returns <see langword="null"/> when there is no usable odometer reading.
    /// </summary>
    /// <param name="odometerKm">Latest odometer reading in kilometres.</param>
    /// <param name="earlierOdometerKm">Earlier odometer reading used to derive the daily average.</param>
    /// <param name="earlierUtc">When the earlier reading was captured.</param>
    /// <param name="now">Reference moment for the date estimate.</param>
    /// <param name="intervalKm">Service interval in kilometres.</param>
    public static ServiceEstimate? EstimateService(
        double? odometerKm,
        double? earlierOdometerKm,
        DateTimeOffset? earlierUtc,
        DateTimeOffset now,
        double intervalKm = DefaultServiceIntervalKm)
    {
        if (odometerKm is not > 0 || intervalKm <= 0)
        {
            return null;
        }

        var nextDueAt = Math.Ceiling(odometerKm.Value / intervalKm) * intervalKm;
        var kmUntilDue = Math.Round(Math.Max(0, nextDueAt - odometerKm.Value), 1);

        double? averagePerDay = null;
        if (earlierOdometerKm is > 0 && earlierUtc is not null)
        {
            var driven = odometerKm.Value - earlierOdometerKm.Value;
            var days = (now - earlierUtc.Value).TotalDays;
            if (driven > 0 && days >= 1)
            {
                averagePerDay = driven / days;
            }
        }

        var daysUntilDue = averagePerDay is > 0
            ? (int)Math.Ceiling(kmUntilDue / averagePerDay.Value)
            : (int?)null;

        return new ServiceEstimate(
            IntervalKm: intervalKm,
            OdometerKm: odometerKm.Value,
            KmUntilDue: kmUntilDue,
            AverageKmPerDay: averagePerDay is null ? null : Math.Round(averagePerDay.Value, 1),
            DaysUntilDue: daysUntilDue,
            DueUtc: daysUntilDue is null ? null : now.AddDays(daysUntilDue.Value));
    }

    private static bool HasEndpoints(TripRecord trip) =>
        trip.StartLat is not null && trip.StartLon is not null &&
        trip.EndLat is not null && trip.EndLon is not null;

    private static bool IsSameRoute(TripRecord reference, TripRecord candidate, double radiusKm) =>
        RouteGeometry.DistanceKm(
            reference.StartLat!.Value, reference.StartLon!.Value,
            candidate.StartLat!.Value, candidate.StartLon!.Value) <= radiusKm &&
        RouteGeometry.DistanceKm(
            reference.EndLat!.Value, reference.EndLon!.Value,
            candidate.EndLat!.Value, candidate.EndLon!.Value) <= radiusKm;

    private static RecurringRoute BuildRoute(List<TripRecord> trips, double radiusKm)
    {
        var first = trips[0];
        var totalDistance = trips.Sum(trip => Math.Max(0, trip.DistanceKm));
        var speeds = trips
            .Where(trip => trip.AvgSpeedKmh is > 0)
            .Select(trip => trip.AvgSpeedKmh!.Value)
            .ToList();
        var withEnergy = trips
            .Where(trip => trip.EnergyKwh is > 0 && trip.DistanceKm > 0)
            .ToList();
        var energyDistance = withEnergy.Sum(trip => trip.DistanceKm);

        return new RecurringRoute(
            StartLat: first.StartLat!.Value,
            StartLon: first.StartLon!.Value,
            EndLat: first.EndLat!.Value,
            EndLon: first.EndLon!.Value,
            IsRoundTrip: RouteGeometry.DistanceKm(
                first.StartLat.Value, first.StartLon.Value,
                first.EndLat.Value, first.EndLon.Value) <= radiusKm,
            TripCount: trips.Count,
            TotalDistanceKm: Math.Round(totalDistance, 1),
            AverageDistanceKm: Math.Round(totalDistance / trips.Count, 1),
            AverageDurationMinutes: (int)Math.Round(trips.Average(trip => (double)Math.Max(0, trip.DurationMinutes))),
            AverageSpeedKmh: speeds.Count == 0 ? null : Math.Round(speeds.Average(), 1),
            AverageKwhPer100Km: energyDistance > 0
                ? Math.Round(withEnergy.Sum(trip => trip.EnergyKwh!.Value) / energyDistance * 100, 1)
                : null,
            FirstStartedUtc: trips.Min(trip => trip.StartedUtc),
            LastStartedUtc: trips.Max(trip => trip.StartedUtc));
    }
}
