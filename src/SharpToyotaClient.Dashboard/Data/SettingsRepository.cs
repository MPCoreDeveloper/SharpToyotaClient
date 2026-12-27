namespace SharpToyotaClient.Dashboard.Data;

/// <summary>Well-known <c>app_settings</c> keys.</summary>
public static class SettingKeys
{
    /// <summary>Timestamp of the last successful trip sync.</summary>
    public const string LastTripSyncUtc = "trips.last_sync_utc";

    /// <summary>Timestamp of the last successful status sync.</summary>
    public const string LastStatusSyncUtc = "status.last_sync_utc";

    /// <summary>Poll interval override in minutes (empty = use configuration).</summary>
    public const string PollIntervalMinutes = "sync.interval_minutes";
}

/// <summary>Reads and writes the <c>app_settings</c> key/value table.</summary>
public sealed class SettingsRepository(DashboardDatabase database)
{
    /// <summary>Returns the stored value or <see langword="null"/>.</summary>
    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery("SELECT value FROM app_settings WHERE key = @key",
                new Dictionary<string, object?> { ["@key"] = key }),
            cancellationToken).ConfigureAwait(false);

        return rows.Count == 0 ? null : rows[0].AsString("value");
    }

    /// <summary>Returns the stored timestamp or <see langword="null"/>.</summary>
    public async Task<DateTimeOffset?> GetDateAsync(string key, CancellationToken cancellationToken = default)
    {
        var value = await GetAsync(key, cancellationToken).ConfigureAwait(false);
        return DateTimeOffset.TryParse(value, out var parsed) ? parsed : null;
    }

    /// <summary>Inserts or replaces a value.</summary>
    public Task SetAsync(string key, string value, CancellationToken cancellationToken = default) =>
        database.WriteAsync(db => db.ExecuteSQL(
            "INSERT INTO app_settings (key, value, updated_utc) VALUES (@key, @value, @updated) " +
            "ON CONFLICT (key) DO UPDATE SET value = excluded.value, updated_utc = excluded.updated_utc",
            new Dictionary<string, object?>
            {
                ["@key"] = key,
                ["@value"] = value,
                ["@updated"] = DateTimeOffset.UtcNow.ToDb(),
            }), cancellationToken).AsTask();

    /// <summary>Removes a setting.</summary>
    public Task RemoveAsync(string key, CancellationToken cancellationToken = default) =>
        database.WriteAsync(db => db.ExecuteSQL("DELETE FROM app_settings WHERE key = @key",
            new Dictionary<string, object?> { ["@key"] = key }), cancellationToken).AsTask();

    /// <summary>Returns all settings, ordered by key.</summary>
    public async Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery("SELECT key, value FROM app_settings ORDER BY key"),
            cancellationToken).ConfigureAwait(false);

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var key = row.AsString("key");
            if (!string.IsNullOrWhiteSpace(key))
            {
                result[key] = row.AsString("value") ?? string.Empty;
            }
        }

        return result;
    }
}
