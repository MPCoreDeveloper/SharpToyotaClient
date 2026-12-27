using System.Text.Json;

namespace SharpToyotaClient.Dashboard.Data;

/// <summary>Reads and writes the <c>vehicle_snapshots</c> table.</summary>
public sealed class SnapshotRepository(DashboardDatabase database)
{
    private const string Columns =
        "id, vin, captured_utc, stored_utc, source, battery_level, ev_range_km, odometer_km, " +
        "charging_status, minutes_to_full, climate_on, climate_target_c, locked, open_doors, " +
        "open_windows, latitude, longitude, location_name, raw_json";

    private const string InsertSql = """
        INSERT INTO vehicle_snapshots (id, vin, captured_utc, stored_utc, source, battery_level,
            ev_range_km, odometer_km, charging_status, minutes_to_full, climate_on,
            climate_target_c, locked, open_doors, open_windows, latitude, longitude, location_name, raw_json)
        VALUES (@id, @vin, @captured, @stored, @source, @battery, @ev_range, @odometer,
            @charging, @minutes, @climate_on, @climate_target, @locked, @open_doors, @open_windows,
            @latitude, @longitude, @location, @raw)
        """;

    /// <summary>Stores one immutable snapshot.</summary>
    public Task AddAsync(SnapshotRecord snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var parameters = new Dictionary<string, object?>
        {
            ["@id"] = snapshot.Id,
            ["@vin"] = snapshot.Vin,
            ["@captured"] = snapshot.CapturedUtc.ToDb(),
            ["@stored"] = snapshot.StoredUtc.ToDb(),
            ["@source"] = snapshot.Source,
            ["@battery"] = snapshot.BatteryLevel.OrDbNull(),
            ["@ev_range"] = snapshot.EvRangeKm.OrDbNull(),
            ["@odometer"] = snapshot.OdometerKm.OrDbNull(),
            ["@charging"] = snapshot.ChargingStatus.OrDbNull(),
            ["@minutes"] = snapshot.MinutesToFull.OrDbNull(),
            ["@climate_on"] = ToDbBool(snapshot.ClimateOn),
            ["@climate_target"] = snapshot.ClimateTargetC.OrDbNull(),
            ["@locked"] = ToDbBool(snapshot.Locked),
            ["@open_doors"] = JsonSerializer.Serialize(snapshot.OpenDoors),
            ["@open_windows"] = JsonSerializer.Serialize(snapshot.OpenWindows),
            ["@latitude"] = snapshot.Latitude.OrDbNull(),
            ["@longitude"] = snapshot.Longitude.OrDbNull(),
            ["@location"] = snapshot.LocationName.OrDbNull(),
            ["@raw"] = snapshot.RawJson.OrDbNull(),
        };

        return database.WriteAsync(db => db.ExecuteSQL(InsertSql, parameters), cancellationToken).AsTask();
    }

    /// <summary>Returns the newest snapshot for a vehicle, or <see langword="null"/>.</summary>
    /// <remarks>
    /// <c>captured_utc</c> is Toyota's own last-update time and only moves when the car reports, so two
    /// syncs of a parked vehicle share it; <c>stored_utc</c> breaks the tie in favour of the newest row.
    /// </remarks>
    public async Task<SnapshotRecord?> GetLatestAsync(string vin, CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                $"SELECT {Columns} FROM vehicle_snapshots WHERE vin = @vin " +
                "ORDER BY captured_utc DESC, stored_utc DESC LIMIT 1",
                new Dictionary<string, object?> { ["@vin"] = vin }),
            cancellationToken).ConfigureAwait(false);

        return rows.Count == 0 ? null : Map(rows[0]);
    }

    /// <summary>Returns the newest snapshot per vehicle, keyed by VIN.</summary>
    /// <remarks>
    /// One indexed <c>WHERE vin = ? ORDER BY captured_utc DESC LIMIT 1</c> query per vehicle instead of one
    /// global <c>ORDER BY … LIMIT n</c> scan: it uses the <c>(vin, captured_utc)</c> index and keeps the
    /// result set bounded on installs with years of history.
    /// </remarks>
    public async Task<IReadOnlyDictionary<string, SnapshotRecord>> GetLatestForAllAsync(
        CancellationToken cancellationToken = default)
    {
        var vins = await database.ReadAsync(
            db => db.ExecuteQuery("SELECT vin FROM vehicles ORDER BY vin")
                .Select(row => row.AsString("vin"))
                .Where(vin => !string.IsNullOrWhiteSpace(vin))
                .Select(vin => vin!)
                .ToList(),
            cancellationToken).ConfigureAwait(false);

        var result = new Dictionary<string, SnapshotRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var vin in vins)
        {
            var latest = await GetLatestAsync(vin, cancellationToken).ConfigureAwait(false);
            if (latest is not null)
            {
                result[vin] = latest;
            }
        }

        return result;
    }

    /// <summary>Returns snapshots for a vehicle since <paramref name="fromUtc"/>, newest first.</summary>
    public async Task<IReadOnlyList<SnapshotRecord>> GetHistoryAsync(
        string vin,
        DateTimeOffset fromUtc,
        int limit = 500,
        CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                $"SELECT {Columns} FROM vehicle_snapshots WHERE vin = @vin AND captured_utc >= @from " +
                "ORDER BY captured_utc DESC, stored_utc DESC LIMIT @limit",
                new Dictionary<string, object?>
                {
                    ["@vin"] = vin,
                    ["@from"] = fromUtc.ToDb(),
                    ["@limit"] = Math.Clamp(limit, 1, 5000),
                }),
            cancellationToken).ConfigureAwait(false);

        return rows.Select(Map).ToList();
    }

    /// <summary>
    /// Returns snapshots for the energy engine: enough history for charging-session detection, with a
    /// higher row cap than the UI history (5-minute polling produces ~288 rows per day).
    /// </summary>
    /// <remarks>
    /// Only snapshots that carry a state of charge are relevant, which halves the rows on cars that
    /// report battery data on every sync but keeps the result bounded for a single-file table scan.
    /// </remarks>
    public async Task<IReadOnlyList<SnapshotRecord>> GetEnergyHistoryAsync(
        string vin,
        DateTimeOffset fromUtc,
        CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                $"SELECT {Columns} FROM vehicle_snapshots " +
                "WHERE vin = @vin AND captured_utc >= @from " +
                "ORDER BY captured_utc ASC, stored_utc ASC LIMIT @limit",
                new Dictionary<string, object?>
                {
                    ["@vin"] = vin,
                    ["@from"] = fromUtc.ToDb(),
                    ["@limit"] = 50_000,
                }),
            cancellationToken).ConfigureAwait(false);

        return rows
            .Select(Map)
            .Where(snapshot => snapshot.BatteryLevel is not null)
            .ToList();
    }

    /// <summary>Returns snapshots in a closed time range, oldest first (used for charging curves).</summary>
    public async Task<IReadOnlyList<SnapshotRecord>> GetRangeAsync(
        string vin,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        int limit = 5000,
        CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                $"SELECT {Columns} FROM vehicle_snapshots " +
                "WHERE vin = @vin AND captured_utc >= @from AND captured_utc <= @to " +
                "ORDER BY captured_utc ASC, stored_utc ASC LIMIT @limit",
                new Dictionary<string, object?>
                {
                    ["@vin"] = vin,
                    ["@from"] = fromUtc.ToDb(),
                    ["@to"] = toUtc.ToDb(),
                    ["@limit"] = Math.Clamp(limit, 1, 50_000),
                }),
            cancellationToken).ConfigureAwait(false);

        return rows
            .Select(Map)
            .Where(snapshot => snapshot.BatteryLevel is not null)
            .ToList();
    }

    /// <summary>Returns the latest snapshot per day, oldest first, for charting.</summary>
    public async Task<IReadOnlyList<SnapshotRecord>> GetDailyTrendAsync(
        string vin,
        DateTimeOffset fromUtc,
        CancellationToken cancellationToken = default)
    {
        var history = await GetHistoryAsync(vin, fromUtc, 5000, cancellationToken).ConfigureAwait(false);

        return history
            .GroupBy(snapshot => snapshot.CapturedUtc.UtcDateTime.Date)
            .Select(group => group.OrderByDescending(snapshot => snapshot.CapturedUtc)
                .ThenByDescending(snapshot => snapshot.StoredUtc)
                .First())
            .OrderBy(snapshot => snapshot.CapturedUtc)
            .ToList();
    }

    /// <summary>Deletes snapshots older than <paramref name="cutoffUtc"/> and returns the pruned count.</summary>
    public async Task<int> PruneAsync(DateTimeOffset cutoffUtc, CancellationToken cancellationToken = default)
    {
        return await database.WriteAsync(db =>
        {
            var countBefore = Count(db);
            db.ExecuteSQL("DELETE FROM vehicle_snapshots WHERE captured_utc < @cutoff",
                new Dictionary<string, object?> { ["@cutoff"] = cutoffUtc.ToDb() });
            return countBefore - Count(db);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Total number of stored snapshots.</summary>
    public async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery("SELECT COUNT(*) AS total FROM vehicle_snapshots"),
            cancellationToken).ConfigureAwait(false);

        return rows.Count == 0 ? 0 : rows[0].AsInt("total") ?? 0;
    }

    private static int Count(SharpCoreDB.Interfaces.IDatabase db)
    {
        var rows = db.ExecuteQuery("SELECT COUNT(*) AS total FROM vehicle_snapshots");
        return rows.Count == 0 ? 0 : rows[0].AsInt("total") ?? 0;
    }

    internal static object ToDbBool(bool? value) =>
        value is null ? DBNull.Value : value.Value ? 1 : 0;

    private static SnapshotRecord Map(IReadOnlyDictionary<string, object> row) => new()
    {
        Id = row.AsString("id") ?? string.Empty,
        Vin = row.AsString("vin") ?? string.Empty,
        CapturedUtc = row.AsDate("captured_utc") ?? DateTimeOffset.UtcNow,
        StoredUtc = row.AsDate("stored_utc") ?? DateTimeOffset.UtcNow,
        Source = row.AsString("source") ?? "sync",
        BatteryLevel = row.AsInt("battery_level"),
        EvRangeKm = row.AsDouble("ev_range_km"),
        OdometerKm = row.AsDouble("odometer_km"),
        ChargingStatus = row.AsString("charging_status"),
        MinutesToFull = row.AsInt("minutes_to_full"),
        ClimateOn = row.AsBool("climate_on"),
        ClimateTargetC = row.AsDouble("climate_target_c"),
        Locked = row.AsBool("locked"),
        OpenDoors = ParseList(row.AsString("open_doors")),
        OpenWindows = ParseList(row.AsString("open_windows")),
        Latitude = row.AsDouble("latitude"),
        Longitude = row.AsDouble("longitude"),
        LocationName = row.AsString("location_name"),
        RawJson = row.AsString("raw_json"),
    };

    private static IReadOnlyList<string> ParseList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<string[]>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

}

