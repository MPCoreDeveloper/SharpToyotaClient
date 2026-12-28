using System.Text.Json;

namespace SharpToyotaClient.Dashboard.Data;

/// <summary>Aggregated trip figures for a period.</summary>
/// <param name="TripCount">Number of trips.</param>
/// <param name="DistanceKm">Sum of trip distances.</param>
/// <param name="DurationMinutes">Sum of trip durations.</param>
public sealed record TripTotals(int TripCount, double DistanceKm, int DurationMinutes);

/// <summary>One week of trip aggregates for the statistics page.</summary>
/// <param name="WeekStart">Monday of the ISO week (UTC).</param>
/// <param name="Totals">Aggregates for that week.</param>
public sealed record WeeklyTripStats(DateOnly WeekStart, TripTotals Totals);

/// <summary>Reads and writes the <c>trips</c> table.</summary>
public sealed class TripRepository(DashboardDatabase database)
{
    private const string Columns =
        "trip_id, vin, started_utc, ended_utc, distance_km, duration_minutes, avg_speed_kmh, max_speed_kmh, " +
        "start_lat, start_lon, end_lat, end_lon, route_json, synced_utc";

    private const string UpsertSql = """
        INSERT INTO trips (trip_id, vin, started_utc, ended_utc, distance_km, duration_minutes, avg_speed_kmh,
            max_speed_kmh, start_lat, start_lon, end_lat, end_lon, route_json, synced_utc)
        VALUES (@trip_id, @vin, @started, @ended, @distance, @duration, @avg_speed, @max_speed,
            @start_lat, @start_lon, @end_lat, @end_lon, @route, @synced)
        ON CONFLICT (trip_id) DO UPDATE SET
            ended_utc = excluded.ended_utc,
            distance_km = excluded.distance_km,
            duration_minutes = excluded.duration_minutes,
            avg_speed_kmh = excluded.avg_speed_kmh,
            max_speed_kmh = excluded.max_speed_kmh,
            start_lat = excluded.start_lat,
            start_lon = excluded.start_lon,
            end_lat = excluded.end_lat,
            end_lon = excluded.end_lon,
            route_json = COALESCE(excluded.route_json, route_json),
            synced_utc = excluded.synced_utc
        """;

    /// <summary>Inserts or updates trips by <c>trip_id</c>, so re-syncing the same window is idempotent.</summary>
    /// <remarks>
    /// One statement per trip on purpose. SharpCoreDB 2.3.21 does not honour <c>ON CONFLICT</c> inside
    /// <c>ExecuteBatchSQL</c> (a key that already exists fails with <c>UNIQUE constraint failed</c>), and the
    /// <c>INSERT OR REPLACE</c> workaround hangs inside <c>ExecuteBatchSQLOptimized</c> when a batched replace
    /// turns a nullable column into <c>NULL</c> — measured on this schema, see <c>docs/SHARPCOREDB-NATIVE.md</c>
    /// §7. Batching this path is therefore blocked on the engine, not on us.
    /// </remarks>
    public async Task<int> UpsertManyAsync(
        string vin,
        IReadOnlyList<TripRecord> trips,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trips);

        if (trips.Count == 0)
        {
            return 0;
        }

        return await database.WriteAsync(db =>
        {
            foreach (var trip in trips)
            {
                db.ExecuteSQL(UpsertSql, new Dictionary<string, object?>
                {
                    ["@trip_id"] = trip.TripId,
                    ["@vin"] = string.IsNullOrWhiteSpace(trip.Vin) ? vin : trip.Vin,
                    ["@started"] = trip.StartedUtc.ToDb(),
                    ["@ended"] = trip.EndedUtc.ToDb(),
                    ["@distance"] = trip.DistanceKm,
                    ["@duration"] = trip.DurationMinutes,
                    ["@avg_speed"] = trip.AvgSpeedKmh.OrDbNull(),
                    ["@max_speed"] = trip.MaxSpeedKmh.OrDbNull(),
                    ["@start_lat"] = trip.StartLat.OrDbNull(),
                    ["@start_lon"] = trip.StartLon.OrDbNull(),
                    ["@end_lat"] = trip.EndLat.OrDbNull(),
                    ["@end_lon"] = trip.EndLon.OrDbNull(),
                    ["@route"] = trip.RouteJson.OrDbNull(),
                    ["@synced"] = trip.SyncedUtc.ToDb(),
                });
            }

            return trips.Count;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns trips for a vehicle in a date range, newest first.</summary>
    public async Task<IReadOnlyList<TripRecord>> QueryAsync(
        string vin,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        int limit = 200,
        CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                $"SELECT {Columns} FROM trips WHERE vin = @vin AND started_utc >= @from AND started_utc <= @to " +
                "ORDER BY started_utc DESC LIMIT @limit",
                new Dictionary<string, object?>
                {
                    ["@vin"] = vin,
                    ["@from"] = fromUtc.ToDb(),
                    ["@to"] = toUtc.ToDb(),
                    ["@limit"] = Math.Clamp(limit, 1, 5000),
                }),
            cancellationToken).ConfigureAwait(false);

        return rows.Select(Map).ToList();
    }

    /// <summary>Returns every trip in a range (used for statistics and CSV export).</summary>
    public Task<IReadOnlyList<TripRecord>> QueryAllAsync(
        string vin,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken = default) =>
        QueryAsync(vin, fromUtc, toUtc, 5000, cancellationToken);

    /// <summary>Aggregates trips per ISO week, oldest week first.</summary>
    public async Task<IReadOnlyList<WeeklyTripStats>> GetWeeklyStatsAsync(
        string vin,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken = default)
    {
        var trips = await QueryAllAsync(vin, fromUtc, toUtc, cancellationToken).ConfigureAwait(false);

        return trips
            .GroupBy(trip => WeekStart(trip.StartedUtc))
            .OrderBy(group => group.Key)
            .Select(group => new WeeklyTripStats(
                WeekStart: group.Key,
                Totals: new TripTotals(
                    TripCount: group.Count(),
                    DistanceKm: Math.Round(group.Sum(trip => trip.DistanceKm), 1),
                    DurationMinutes: group.Sum(trip => trip.DurationMinutes))))
            .ToList();
    }

    /// <summary>Totals for a set of trips.</summary>
    public static TripTotals Summarise(IReadOnlyList<TripRecord> trips) => new(
        TripCount: trips.Count,
        DistanceKm: Math.Round(trips.Sum(trip => trip.DistanceKm), 1),
        DurationMinutes: trips.Sum(trip => trip.DurationMinutes));

    /// <summary>Monday (UTC) of the week that contains <paramref name="moment"/>.</summary>
    public static DateOnly WeekStart(DateTimeOffset moment)
    {
        var date = DateOnly.FromDateTime(moment.UtcDateTime);
        var delta = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-delta);
    }

    /// <summary>Number of stored trips for a vehicle.</summary>
    public async Task<int> CountAsync(string vin, CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery("SELECT COUNT(*) AS total FROM trips WHERE vin = @vin",
                new Dictionary<string, object?> { ["@vin"] = vin }),
            cancellationToken).ConfigureAwait(false);

        return rows.Count == 0 ? 0 : rows[0].AsInt("total") ?? 0;
    }

    private static TripRecord Map(IReadOnlyDictionary<string, object> row) => new()
    {
        TripId = row.AsString("trip_id") ?? string.Empty,
        Vin = row.AsString("vin") ?? string.Empty,
        StartedUtc = row.AsDate("started_utc") ?? DateTimeOffset.UtcNow,
        EndedUtc = row.AsDate("ended_utc"),
        DistanceKm = row.AsDouble("distance_km") ?? 0,
        DurationMinutes = row.AsInt("duration_minutes") ?? 0,
        AvgSpeedKmh = row.AsDouble("avg_speed_kmh"),
        MaxSpeedKmh = row.AsDouble("max_speed_kmh"),
        StartLat = row.AsDouble("start_lat"),
        StartLon = row.AsDouble("start_lon"),
        EndLat = row.AsDouble("end_lat"),
        EndLon = row.AsDouble("end_lon"),
        RouteJson = row.AsString("route_json"),
        SyncedUtc = row.AsDate("synced_utc") ?? DateTimeOffset.UtcNow,
    };

    /// <summary>Serialises route points so a trip row stays self-contained.</summary>
    public static string? SerialiseRoute(IEnumerable<(double Lat, double Lon)>? route)
    {
        if (route is null)
        {
            return null;
        }

        var points = route.ToList();
        return points.Count == 0 ? null : JsonSerializer.Serialize(points.Select(p => new[] { p.Lat, p.Lon }));
    }
}

