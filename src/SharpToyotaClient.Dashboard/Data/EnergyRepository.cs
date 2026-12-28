namespace SharpToyotaClient.Dashboard.Data;

/// <summary>
/// Persists the EV energy accounting: derived charging sessions, per-trip energy, external meter
/// readings, ambient temperatures and per-session meter overrides.
/// </summary>
/// <remarks>
/// Sessions and trip energy are derived data: they are recomputed from snapshots and replaced per
/// vehicle, so the table can never drift from the snapshots. Manual meter readings live in a
/// separate override table so a recomputation does not lose them.
/// </remarks>
public sealed class EnergyRepository(DashboardDatabase database)
{
    private const string SessionColumns =
        "id, vin, started_utc, ended_utc, start_soc, end_soc, start_odometer_km, end_odometer_km, " +
        "duration_minutes, battery_kwh, metered_kwh, meter_source, loss_kwh, efficiency_pct, " +
        "avg_power_kw, peak_power_kw, power_type, cost, price_per_kwh, complete, updated_utc";

    private const string SessionUpsertSql = """
        INSERT INTO energy_sessions (id, vin, started_utc, ended_utc, start_soc, end_soc,
            start_odometer_km, end_odometer_km, duration_minutes, battery_kwh, metered_kwh,
            meter_source, loss_kwh, efficiency_pct, avg_power_kw, peak_power_kw, power_type,
            cost, price_per_kwh, complete, updated_utc)
        VALUES (@id, @vin, @started, @ended, @start_soc, @end_soc, @start_odometer, @end_odometer,
            @duration, @battery, @metered, @meter_source, @loss, @efficiency, @avg_power, @peak_power,
            @power_type, @cost, @price, @complete, @updated)
        ON CONFLICT (id) DO UPDATE SET
            ended_utc = excluded.ended_utc,
            start_soc = excluded.start_soc,
            end_soc = excluded.end_soc,
            start_odometer_km = excluded.start_odometer_km,
            end_odometer_km = excluded.end_odometer_km,
            duration_minutes = excluded.duration_minutes,
            battery_kwh = excluded.battery_kwh,
            metered_kwh = excluded.metered_kwh,
            meter_source = excluded.meter_source,
            loss_kwh = excluded.loss_kwh,
            efficiency_pct = excluded.efficiency_pct,
            avg_power_kw = excluded.avg_power_kw,
            peak_power_kw = excluded.peak_power_kw,
            power_type = excluded.power_type,
            cost = excluded.cost,
            price_per_kwh = excluded.price_per_kwh,
            complete = excluded.complete,
            updated_utc = excluded.updated_utc
        """;

    /// <summary>Replaces every derived session for a vehicle that started at or after <paramref name="fromUtc"/>.</summary>
    /// <remarks>
    /// Deliberately still one statement per session. A batched variant (range delete, then every session as one
    /// <c>INSERT OR REPLACE</c> batch) was measured to hang inside
    /// <c>SingleFileDatabaseBatchExtension.ExecuteBatchSQLOptimized</c> on this schema — see
    /// <c>docs/SHARPCOREDB-NATIVE.md</c> §7 — so the derived sessions stay on the per-statement path until that is
    /// understood. The delete and the inserts share one write gate acquisition, so the table is still consistent.
    /// </remarks>
    public async Task ReplaceSessionsAsync(
        string vin,
        DateTimeOffset fromUtc,
        IReadOnlyList<ChargingSessionRecord> sessions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        await database.WriteAsync(db =>
        {
            db.ExecuteSQL(
                "DELETE FROM energy_sessions WHERE vin = @vin AND started_utc >= @from",
                new Dictionary<string, object?>
                {
                    ["@vin"] = vin,
                    ["@from"] = fromUtc.ToDb(),
                });

            foreach (var session in sessions)
            {
                db.ExecuteSQL(SessionUpsertSql, new Dictionary<string, object?>
                {
                    ["@id"] = session.Id,
                    ["@vin"] = session.Vin,
                    ["@started"] = session.StartedUtc.ToDb(),
                    ["@ended"] = session.EndedUtc.ToDb(),
                    ["@start_soc"] = session.StartSoc.OrDbNull(),
                    ["@end_soc"] = session.EndSoc.OrDbNull(),
                    ["@start_odometer"] = session.StartOdometerKm.OrDbNull(),
                    ["@end_odometer"] = session.EndOdometerKm.OrDbNull(),
                    ["@duration"] = session.DurationMinutes,
                    ["@battery"] = session.BatteryKwh,
                    ["@metered"] = session.MeteredKwh.OrDbNull(),
                    ["@meter_source"] = session.MeterSource,
                    ["@loss"] = session.LossKwh.OrDbNull(),
                    ["@efficiency"] = session.EfficiencyPercent.OrDbNull(),
                    ["@avg_power"] = session.AvgPowerKw.OrDbNull(),
                    ["@peak_power"] = session.PeakPowerKw.OrDbNull(),
                    ["@power_type"] = session.PowerType,
                    ["@cost"] = session.Cost.OrDbNull(),
                    ["@price"] = session.PricePerKwh.OrDbNull(),
                    ["@complete"] = session.IsComplete ? 1 : 0,
                    ["@updated"] = session.UpdatedUtc.ToDb(),
                });
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns sessions that started inside the range, newest first.</summary>
    public async Task<IReadOnlyList<ChargingSessionRecord>> GetSessionsAsync(
        string vin,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        int limit = 500,
        CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                $"SELECT {SessionColumns} FROM energy_sessions " +
                "WHERE vin = @vin AND started_utc >= @from AND started_utc <= @to " +
                "ORDER BY started_utc DESC LIMIT @limit",
                new Dictionary<string, object?>
                {
                    ["@vin"] = vin,
                    ["@from"] = fromUtc.ToDb(),
                    ["@to"] = toUtc.ToDb(),
                    ["@limit"] = Math.Clamp(limit, 1, 2000),
                }),
            cancellationToken).ConfigureAwait(false);

        return rows.Select(MapSession).ToList();
    }

    /// <summary>Returns one session by id, or <see langword="null"/>.</summary>
    public async Task<ChargingSessionRecord?> GetSessionAsync(
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                $"SELECT {SessionColumns} FROM energy_sessions WHERE id = @id LIMIT 1",
                new Dictionary<string, object?> { ["@id"] = sessionId }),
            cancellationToken).ConfigureAwait(false);

        return rows.Count == 0 ? null : MapSession(rows[0]);
    }

    private static ChargingSessionRecord MapSession(IReadOnlyDictionary<string, object> row) => new()
    {
        Id = row.AsString("id") ?? string.Empty,
        Vin = row.AsString("vin") ?? string.Empty,
        StartedUtc = row.AsDate("started_utc") ?? DateTimeOffset.UtcNow,
        EndedUtc = row.AsDate("ended_utc"),
        StartSoc = row.AsInt("start_soc"),
        EndSoc = row.AsInt("end_soc"),
        StartOdometerKm = row.AsDouble("start_odometer_km"),
        EndOdometerKm = row.AsDouble("end_odometer_km"),
        DurationMinutes = row.AsInt("duration_minutes") ?? 0,
        BatteryKwh = row.AsDouble("battery_kwh") ?? 0,
        MeteredKwh = row.AsDouble("metered_kwh"),
        MeterSource = row.AsString("meter_source") ?? "estimated",
        LossKwh = row.AsDouble("loss_kwh"),
        EfficiencyPercent = row.AsDouble("efficiency_pct"),
        AvgPowerKw = row.AsDouble("avg_power_kw"),
        PeakPowerKw = row.AsDouble("peak_power_kw"),
        PowerType = row.AsString("power_type") ?? "unknown",
        Cost = row.AsDouble("cost"),
        PricePerKwh = row.AsDouble("price_per_kwh"),
        IsComplete = row.AsBool("complete") ?? false,
        UpdatedUtc = row.AsDate("updated_utc") ?? DateTimeOffset.UtcNow,
    };

    /// <summary>Inserts or updates the derived energy for a batch of trips.</summary>
    /// <remarks>
    /// One statement per record on purpose: a batched <c>INSERT OR REPLACE</c> of this table hung inside
    /// <c>ExecuteBatchSQLOptimized</c> on SharpCoreDB 2.3.21 when the replace turned <c>start_soc</c>/<c>end_soc</c>
    /// into <c>NULL</c> (see <c>docs/SHARPCOREDB-NATIVE.md</c> §7).
    /// </remarks>
    public async Task UpsertTripEnergyAsync(
        IReadOnlyList<TripEnergyRecord> records,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(records);
        if (records.Count == 0)
        {
            return;
        }

        await database.WriteAsync(db =>
        {
            foreach (var record in records)
            {
                db.ExecuteSQL(
                    """
                    INSERT INTO trip_energy (trip_id, vin, started_utc, distance_km, energy_kwh,
                        kwh_per_100km, start_soc, end_soc, method, updated_utc)
                    VALUES (@trip_id, @vin, @started, @distance, @energy, @per100, @start_soc,
                        @end_soc, @method, @updated)
                    ON CONFLICT (trip_id) DO UPDATE SET
                        distance_km = excluded.distance_km,
                        energy_kwh = excluded.energy_kwh,
                        kwh_per_100km = excluded.kwh_per_100km,
                        start_soc = excluded.start_soc,
                        end_soc = excluded.end_soc,
                        method = excluded.method,
                        updated_utc = excluded.updated_utc
                    """,
                    new Dictionary<string, object?>
                    {
                        ["@trip_id"] = record.TripId,
                        ["@vin"] = record.Vin,
                        ["@started"] = record.StartedUtc.ToDb(),
                        ["@distance"] = record.DistanceKm,
                        ["@energy"] = record.EnergyKwh,
                        ["@per100"] = record.KwhPer100Km.OrDbNull(),
                        ["@start_soc"] = record.StartSoc.OrDbNull(),
                        ["@end_soc"] = record.EndSoc.OrDbNull(),
                        ["@method"] = record.Method,
                        ["@updated"] = record.UpdatedUtc.ToDb(),
                    });
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns the derived trip energy rows in a range.</summary>
    public async Task<IReadOnlyList<TripEnergyRecord>> GetTripEnergyAsync(
        string vin,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                "SELECT trip_id, vin, started_utc, distance_km, energy_kwh, kwh_per_100km, " +
                "start_soc, end_soc, method, updated_utc FROM trip_energy " +
                "WHERE vin = @vin AND started_utc >= @from AND started_utc <= @to LIMIT 5000",
                new Dictionary<string, object?>
                {
                    ["@vin"] = vin,
                    ["@from"] = fromUtc.ToDb(),
                    ["@to"] = toUtc.ToDb(),
                }),
            cancellationToken).ConfigureAwait(false);

        return rows.Select(row => new TripEnergyRecord(
            TripId: row.AsString("trip_id") ?? string.Empty,
            Vin: row.AsString("vin") ?? string.Empty,
            StartedUtc: row.AsDate("started_utc") ?? DateTimeOffset.UtcNow,
            DistanceKm: row.AsDouble("distance_km") ?? 0,
            EnergyKwh: row.AsDouble("energy_kwh") ?? 0,
            KwhPer100Km: row.AsDouble("kwh_per_100km"),
            StartSoc: row.AsInt("start_soc"),
            EndSoc: row.AsInt("end_soc"),
            Method: row.AsString("method") ?? "estimate",
            UpdatedUtc: row.AsDate("updated_utc") ?? DateTimeOffset.UtcNow)).ToList();
    }

    /// <summary>Stores a cumulative kWh reading from an external charger counter.</summary>
    public Task AddMeterReadingAsync(MeterReadingRecord reading, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reading);

        return database.WriteAsync(db => db.ExecuteSQL(
            "INSERT INTO meter_readings (id, vin, source, kwh, reported_utc) " +
            "VALUES (@id, @vin, @source, @kwh, @reported) " +
            "ON CONFLICT (id) DO UPDATE SET kwh = excluded.kwh, reported_utc = excluded.reported_utc",
            new Dictionary<string, object?>
            {
                ["@id"] = reading.Id,
                ["@vin"] = reading.Vin,
                ["@source"] = reading.Source,
                ["@kwh"] = reading.Kwh,
                ["@reported"] = reading.ReportedUtc.ToDb(),
            }), cancellationToken).AsTask();
    }

    /// <summary>Returns the meter readings in a range, oldest first (needed to compute deltas).</summary>
    public async Task<IReadOnlyList<MeterReadingRecord>> GetMeterReadingsAsync(
        string vin,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                "SELECT id, vin, source, kwh, reported_utc FROM meter_readings " +
                "WHERE vin = @vin AND reported_utc >= @from AND reported_utc <= @to LIMIT 5000",
                new Dictionary<string, object?>
                {
                    ["@vin"] = vin,
                    ["@from"] = fromUtc.ToDb(),
                    ["@to"] = toUtc.ToDb(),
                }),
            cancellationToken).ConfigureAwait(false);

        return rows
            .Select(row => new MeterReadingRecord(
                Id: row.AsString("id") ?? string.Empty,
                Vin: row.AsString("vin") ?? string.Empty,
                Source: row.AsString("source") ?? "charger",
                Kwh: row.AsDouble("kwh") ?? 0,
                ReportedUtc: row.AsDate("reported_utc") ?? DateTimeOffset.UtcNow))
            .OrderBy(reading => reading.ReportedUtc)
            .ToList();
    }

    /// <summary>Stores an ambient temperature reading.</summary>
    public Task AddAmbientTemperatureAsync(
        AmbientTemperatureRecord reading,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reading);

        return database.WriteAsync(db => db.ExecuteSQL(
            "INSERT INTO ambient_temperatures (id, vin, temp_c, reported_utc) " +
            "VALUES (@id, @vin, @temp, @reported) " +
            "ON CONFLICT (id) DO UPDATE SET temp_c = excluded.temp_c, reported_utc = excluded.reported_utc",
            new Dictionary<string, object?>
            {
                ["@id"] = reading.Id,
                ["@vin"] = reading.Vin,
                ["@temp"] = reading.TempC,
                ["@reported"] = reading.ReportedUtc.ToDb(),
            }), cancellationToken).AsTask();
    }

    /// <summary>Returns ambient temperatures in a range, oldest first.</summary>
    public async Task<IReadOnlyList<AmbientTemperatureRecord>> GetAmbientTemperaturesAsync(
        string vin,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                "SELECT id, vin, temp_c, reported_utc FROM ambient_temperatures " +
                "WHERE vin = @vin AND reported_utc >= @from AND reported_utc <= @to LIMIT 5000",
                new Dictionary<string, object?>
                {
                    ["@vin"] = vin,
                    ["@from"] = fromUtc.ToDb(),
                    ["@to"] = toUtc.ToDb(),
                }),
            cancellationToken).ConfigureAwait(false);

        return rows
            .Select(row => new AmbientTemperatureRecord(
                Id: row.AsString("id") ?? string.Empty,
                Vin: row.AsString("vin") ?? string.Empty,
                TempC: row.AsDouble("temp_c") ?? 0,
                ReportedUtc: row.AsDate("reported_utc") ?? DateTimeOffset.UtcNow))
            .OrderBy(reading => reading.ReportedUtc)
            .ToList();
    }

    /// <summary>Returns the newest ambient temperature reading for a vehicle, or <see langword="null"/>.</summary>
    /// <remarks>
    /// One indexed <c>WHERE vin = ? ORDER BY reported_utc DESC LIMIT 1</c> query, so the Home Assistant
    /// bridge can publish the outside temperature without scanning the table on every sync cycle.
    /// </remarks>
    public async Task<AmbientTemperatureRecord?> GetLatestAmbientTemperatureAsync(
        string vin,
        CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                "SELECT id, vin, temp_c, reported_utc FROM ambient_temperatures " +
                "WHERE vin = @vin ORDER BY reported_utc DESC LIMIT 1",
                new Dictionary<string, object?>
                {
                    ["@vin"] = vin,
                }),
            cancellationToken).ConfigureAwait(false);

        return rows
            .Select(row => new AmbientTemperatureRecord(
                Id: row.AsString("id") ?? string.Empty,
                Vin: row.AsString("vin") ?? string.Empty,
                TempC: row.AsDouble("temp_c") ?? 0,
                ReportedUtc: row.AsDate("reported_utc") ?? DateTimeOffset.UtcNow))
            .FirstOrDefault();
    }

    /// <summary>Stores a manual meter reading for one session; it survives session recomputation.</summary>
    public Task SetSessionOverrideAsync(
        string sessionId,
        string vin,
        double meterKwh,
        string? note = null,
        CancellationToken cancellationToken = default) =>
        database.WriteAsync(db => db.ExecuteSQL(
            "INSERT INTO energy_session_overrides (session_id, vin, meter_kwh, note, updated_utc) " +
            "VALUES (@id, @vin, @kwh, @note, @updated) " +
            "ON CONFLICT (session_id) DO UPDATE SET meter_kwh = excluded.meter_kwh, " +
            "note = excluded.note, updated_utc = excluded.updated_utc",
            new Dictionary<string, object?>
            {
                ["@id"] = sessionId,
                ["@vin"] = vin,
                ["@kwh"] = meterKwh,
                ["@note"] = note.OrDbNull(),
                ["@updated"] = DateTimeOffset.UtcNow.ToDb(),
            }), cancellationToken).AsTask();

    /// <summary>Removes a manual meter override.</summary>
    public Task ClearSessionOverrideAsync(string sessionId, CancellationToken cancellationToken = default) =>
        database.WriteAsync(db => db.ExecuteSQL(
            "DELETE FROM energy_session_overrides WHERE session_id = @id",
            new Dictionary<string, object?> { ["@id"] = sessionId }), cancellationToken).AsTask();

    /// <summary>Returns the manual meter override per session id.</summary>
    public async Task<IReadOnlyDictionary<string, double>> GetSessionOverridesAsync(
        CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery("SELECT session_id, meter_kwh FROM energy_session_overrides LIMIT 5000"),
            cancellationToken).ConfigureAwait(false);

        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var id = row.AsString("session_id");
            var kwh = row.AsDouble("meter_kwh");
            if (!string.IsNullOrWhiteSpace(id) && kwh is > 0)
            {
                result[id] = kwh.Value;
            }
        }

        return result;
    }

    /// <summary>Deletes derived rows older than <paramref name="cutoffUtc"/> and returns the session count.</summary>
    public async Task<int> PruneAsync(DateTimeOffset cutoffUtc, CancellationToken cancellationToken = default)
    {
        return await database.WriteAsync(db =>
        {
            db.ExecuteSQL(
                "DELETE FROM energy_sessions WHERE started_utc < @cutoff",
                new Dictionary<string, object?> { ["@cutoff"] = cutoffUtc.ToDb() });
            db.ExecuteSQL(
                "DELETE FROM meter_readings WHERE reported_utc < @cutoff",
                new Dictionary<string, object?> { ["@cutoff"] = cutoffUtc.ToDb() });
            db.ExecuteSQL(
                "DELETE FROM ambient_temperatures WHERE reported_utc < @cutoff",
                new Dictionary<string, object?> { ["@cutoff"] = cutoffUtc.ToDb() });

            var rows = db.ExecuteQuery("SELECT COUNT(*) AS total FROM energy_sessions");
            return rows.Count == 0 ? 0 : rows[0].AsInt("total") ?? 0;
        }, cancellationToken).ConfigureAwait(false);
    }
}
