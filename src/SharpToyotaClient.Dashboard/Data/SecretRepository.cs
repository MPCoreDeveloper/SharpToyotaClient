namespace SharpToyotaClient.Dashboard.Data;

/// <summary>Stores secret values (passwords) encrypted by <see cref="SecretProtector"/>.</summary>
public sealed class SecretRepository(DashboardDatabase database)
{
    /// <summary>Inserts or replaces a protected value.</summary>
    public Task SetAsync(string key, string protectedValue, CancellationToken cancellationToken = default) =>
        database.WriteAsync(db => db.ExecuteSQL(
            "INSERT INTO app_secrets (key, value, updated_utc) VALUES (@key, @value, @updated) " +
            "ON CONFLICT (key) DO UPDATE SET value = excluded.value, updated_utc = excluded.updated_utc",
            new Dictionary<string, object?>
            {
                ["@key"] = key,
                ["@value"] = protectedValue,
                ["@updated"] = DateTimeOffset.UtcNow.ToDb(),
            }), cancellationToken).AsTask();

    /// <summary>Returns the protected value or <see langword="null"/>.</summary>
    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery("SELECT value FROM app_secrets WHERE key = @key",
                new Dictionary<string, object?> { ["@key"] = key }),
            cancellationToken).ConfigureAwait(false);

        return rows.Count == 0 ? null : rows[0].AsString("value");
    }

    /// <summary>Removes a secret.</summary>
    public Task RemoveAsync(string key, CancellationToken cancellationToken = default) =>
        database.WriteAsync(db => db.ExecuteSQL("DELETE FROM app_secrets WHERE key = @key",
            new Dictionary<string, object?> { ["@key"] = key }), cancellationToken).AsTask();

    /// <summary>Names of the stored secrets (never their values).</summary>
    public async Task<IReadOnlyList<string>> KeysAsync(CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery("SELECT key FROM app_secrets ORDER BY key"),
            cancellationToken).ConfigureAwait(false);

        return rows.Select(row => row.AsString("key")).Where(key => !string.IsNullOrWhiteSpace(key)).ToList()!;
    }
}
