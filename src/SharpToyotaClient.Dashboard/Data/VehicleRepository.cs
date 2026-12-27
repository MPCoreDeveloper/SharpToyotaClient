namespace SharpToyotaClient.Dashboard.Data;

/// <summary>Reads and writes the <c>vehicles</c> table.</summary>
public sealed class VehicleRepository(DashboardDatabase database)
{
    private const string Columns =
        "vin, nickname, model, year, is_electric, supports_climate, supports_remote_lock, first_seen_utc, last_seen_utc";

    private const string UpsertSql = """
        INSERT INTO vehicles (vin, nickname, model, year, is_electric, supports_climate, supports_remote_lock, first_seen_utc, last_seen_utc)
        VALUES (@vin, @nickname, @model, @year, @is_electric, @supports_climate, @supports_remote_lock, @first_seen, @last_seen)
        ON CONFLICT (vin) DO UPDATE SET
            nickname = excluded.nickname,
            model = excluded.model,
            year = excluded.year,
            is_electric = excluded.is_electric,
            supports_climate = excluded.supports_climate,
            supports_remote_lock = excluded.supports_remote_lock,
            last_seen_utc = excluded.last_seen_utc
        """;

    /// <summary>Inserts or updates a vehicle, preserving the original first-seen timestamp.</summary>
    public Task UpsertAsync(VehicleRecord vehicle, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(vehicle);

        return database.WriteAsync(db => db.ExecuteSQL(UpsertSql, new Dictionary<string, object?>
        {
            ["@vin"] = vehicle.Vin,
            ["@nickname"] = vehicle.Nickname.OrDbNull(),
            ["@model"] = vehicle.Model.OrDbNull(),
            ["@year"] = vehicle.Year.OrDbNull(),
            ["@is_electric"] = vehicle.IsElectric ? 1 : 0,
            ["@supports_climate"] = vehicle.SupportsClimate ? 1 : 0,
            ["@supports_remote_lock"] = vehicle.SupportsRemoteLock ? 1 : 0,
            ["@first_seen"] = vehicle.FirstSeenUtc.ToDb(),
            ["@last_seen"] = vehicle.LastSeenUtc.ToDb(),
        }), cancellationToken).AsTask();
    }

    /// <summary>Returns every known vehicle, ordered by display name.</summary>
    public async Task<IReadOnlyList<VehicleRecord>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery($"SELECT {Columns} FROM vehicles ORDER BY vin"),
            cancellationToken).ConfigureAwait(false);

        return rows.Select(Map).ToList();
    }

    /// <summary>Returns one vehicle or <see langword="null"/>.</summary>
    public async Task<VehicleRecord?> GetAsync(string vin, CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery($"SELECT {Columns} FROM vehicles WHERE vin = @vin",
                new Dictionary<string, object?> { ["@vin"] = vin }),
            cancellationToken).ConfigureAwait(false);

        return rows.Count == 0 ? null : Map(rows[0]);
    }

    /// <summary>Number of known vehicles.</summary>
    public async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery("SELECT COUNT(*) AS total FROM vehicles"),
            cancellationToken).ConfigureAwait(false);

        return rows.Count == 0 ? 0 : rows[0].AsInt("total") ?? 0;
    }

    private static VehicleRecord Map(IReadOnlyDictionary<string, object> row) => new(
        Vin: row.AsString("vin") ?? string.Empty,
        Nickname: row.AsString("nickname"),
        Model: row.AsString("model"),
        Year: row.AsInt("year"),
        IsElectric: row.AsBool("is_electric") ?? false,
        SupportsClimate: row.AsBool("supports_climate") ?? false,
        SupportsRemoteLock: row.AsBool("supports_remote_lock") ?? false,
        FirstSeenUtc: row.AsDate("first_seen_utc") ?? DateTimeOffset.UtcNow,
        LastSeenUtc: row.AsDate("last_seen_utc") ?? DateTimeOffset.UtcNow);
}
