using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Models;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>
/// Maps the MyToyota trips payload onto <see cref="TripRecord"/> rows.
/// </summary>
/// <remarks>
/// Toyota reports <c>summary.length</c> in <b>metres</b> and <c>summary.duration</c> in <b>seconds</b>
/// (verified against a live bZ4X: length 9412, duration 703, averageSpeed 48.2 → 9.4 km in 11.7 min),
/// while <c>averageSpeed</c>/<c>maxSpeed</c> are km/h. The mapper converts to kilometres/minutes and
/// falls back to a derived average speed when the API omits it. EV energy is deliberately not read
/// here: Toyota's <c>fuelConsumption</c> field is fuel-only, so kWh is derived from the state of charge
/// in <see cref="EvEnergy"/>.
/// </remarks>
public static class TripMapper
{
    private const int MaxRoutePoints = 750;
    private const double MetresPerKilometre = 1000d;
    private const double SecondsPerMinute = 60d;
    private const double SecondsPerHour = 3600d;

    /// <summary>Maps every trip in the response, skipping entries without an id or start timestamp.</summary>
    public static IReadOnlyList<TripRecord> Map(
        string vin,
        TripsResponseModel? response,
        DateTimeOffset? now = null)
    {
        var timestamp = now ?? DateTimeOffset.UtcNow;
        var trips = response?.payload?.trips;
        if (trips is null || trips.Count == 0)
        {
            return [];
        }

        var records = new List<TripRecord>(trips.Count);
        foreach (var trip in trips)
        {
            var record = MapOne(vin, trip, timestamp);
            if (record is not null)
            {
                records.Add(record);
            }
        }

        return records;
    }

    /// <summary>Maps one trip, or returns <see langword="null"/> when it cannot be stored reliably.</summary>
    public static TripRecord? MapOne(string vin, Trip trip, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(trip);

        var started = Units.ParseTimestamp(trip.summary?.startTs);
        if (started is null)
        {
            return null;
        }

        var summary = trip.summary;
        var metres = Math.Max(0, summary?.length ?? 0);
        var seconds = Math.Max(0, summary?.duration ?? 0);
        var distanceKm = metres / MetresPerKilometre;
        var durationMinutes = (int)Math.Round(seconds / SecondsPerMinute);

        var averageSpeed = summary?.averageSpeed;
        if (averageSpeed is null && seconds > 0 && distanceKm > 0)
        {
            averageSpeed = Math.Round(distanceKm / (seconds / SecondsPerHour), 1);
        }

        return new TripRecord
        {
            TripId = string.IsNullOrWhiteSpace(trip.id)
                ? $"{vin}-{started.Value.ToUnixTimeSeconds()}"
                : trip.id,
            Vin = vin,
            StartedUtc = started.Value,
            EndedUtc = Units.ParseTimestamp(summary?.endTs),
            DistanceKm = Math.Round((double)distanceKm, 1),
            DurationMinutes = durationMinutes,
            AvgSpeedKmh = averageSpeed is null ? null : Math.Round((double)averageSpeed.Value, 1),
            MaxSpeedKmh = summary?.maxSpeed is null ? null : Math.Round((double)summary.maxSpeed.Value, 1),
            StartLat = summary?.startLat,
            StartLon = summary?.startLon,
            EndLat = summary?.endLat,
            EndLon = summary?.endLon,
            RouteJson = SerialiseRoute(trip.route),
            SyncedUtc = now,
        };
    }

    /// <summary>Serialises the route points (bounded) so a trip row can be used for a map link.</summary>
    public static string? SerialiseRoute(IReadOnlyList<TripRoute>? route)
    {
        if (route is null || route.Count == 0)
        {
            return null;
        }

        var points = route
            .Where(point => point.lat is not null && point.lon is not null)
            .Take(MaxRoutePoints)
            .Select(point => (point.lat!.Value, point.lon!.Value));

        return TripRepository.SerialiseRoute(points);
    }
}
