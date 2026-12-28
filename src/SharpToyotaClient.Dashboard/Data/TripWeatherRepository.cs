namespace SharpToyotaClient.Dashboard.Data;

/// <summary>Stores and reads the historical weather per trip (phase 4 calibration input).</summary>
public sealed class TripWeatherRepository(DashboardDatabase database)
{
    /// <summary>Returns the stored weather per trip id for one vehicle.</summary>
    /// <param name="vin">Vehicle.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IReadOnlyDictionary<string, TripWeatherRecord>> GetForVehicleAsync(
        string vin,
        CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                "SELECT trip_id, vin, temp_c, wind_kmh, wind_from_deg, fetched_utc FROM trip_weather " +
                "WHERE vin = @vin LIMIT 5000",
                new Dictionary<string, object?>
                {
                    ["@vin"] = vin,
                }),
            cancellationToken).ConfigureAwait(false);

        return rows
            .Select(row => new TripWeatherRecord(
                TripId: row.AsString("trip_id") ?? string.Empty,
                Vin: row.AsString("vin") ?? string.Empty,
                TempC: row.AsDouble("temp_c"),
                WindKmh: row.AsDouble("wind_kmh"),
                WindFromDeg: row.AsDouble("wind_from_deg"),
                FetchedUtc: row.AsDate("fetched_utc") ?? DateTimeOffset.UtcNow))
            .Where(record => record.TripId.Length > 0)
            .GroupBy(record => record.TripId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Upserts a batch of trip weather rows.</summary>
    /// <param name="records">Readings to store; duplicates update the row.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <remarks>
    /// One statement per reading on purpose: a batched <c>INSERT OR REPLACE</c> of this table hung inside
    /// <c>ExecuteBatchSQLOptimized</c> on SharpCoreDB 2.3.21 (see <c>docs/SHARPCOREDB-NATIVE.md</c> §7).
    /// </remarks>
    public async Task UpsertAsync(
        IReadOnlyList<TripWeatherRecord> records,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(records);

        foreach (var record in records)
        {
            await database.WriteAsync(db => db.ExecuteSQL(
                "INSERT INTO trip_weather (trip_id, vin, temp_c, wind_kmh, wind_from_deg, fetched_utc) " +
                "VALUES (@trip, @vin, @temp, @wind, @from, @fetched) " +
                "ON CONFLICT (trip_id) DO UPDATE SET temp_c = excluded.temp_c, wind_kmh = excluded.wind_kmh, " +
                "wind_from_deg = excluded.wind_from_deg, fetched_utc = excluded.fetched_utc",
                new Dictionary<string, object?>
                {
                    ["@trip"] = record.TripId,
                    ["@vin"] = record.Vin,
                    ["@temp"] = record.TempC,
                    ["@wind"] = record.WindKmh,
                    ["@from"] = record.WindFromDeg,
                    ["@fetched"] = record.FetchedUtc.ToDb(),
                }), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Removes every stored reading for a vehicle.</summary>
    /// <param name="vin">Vehicle.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task ClearAsync(string vin, CancellationToken cancellationToken = default) =>
        database.WriteAsync(db => db.ExecuteSQL(
            "DELETE FROM trip_weather WHERE vin = @vin",
            new Dictionary<string, object?>
            {
                ["@vin"] = vin,
            }), cancellationToken).AsTask();
}
