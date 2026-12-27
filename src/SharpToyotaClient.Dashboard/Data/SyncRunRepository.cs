namespace SharpToyotaClient.Dashboard.Data;

/// <summary>Reads and writes the <c>sync_runs</c> audit table.</summary>
public sealed class SyncRunRepository(DashboardDatabase database)
{
    private const string Columns = "id, kind, vin, started_utc, finished_utc, outcome, message";

    /// <summary>Records a finished (or still running) sync attempt.</summary>
    public async Task AddAsync(SyncRunRecord run, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(run);

        await database.WriteAsync(db => db.ExecuteSQL(
            "INSERT INTO sync_runs (id, kind, vin, started_utc, finished_utc, outcome, message) " +
            "VALUES (@id, @kind, @vin, @started, @finished, @outcome, @message)",
            new Dictionary<string, object?>
            {
                ["@id"] = run.Id,
                ["@kind"] = run.Kind,
                ["@vin"] = run.Vin.OrDbNull(),
                ["@started"] = run.StartedUtc.ToDb(),
                ["@finished"] = run.FinishedUtc.ToDb(),
                ["@outcome"] = run.Outcome,
                ["@message"] = Truncate(run.Message).OrDbNull(),
            }), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns the most recent runs, newest first.</summary>
    public async Task<IReadOnlyList<SyncRunRecord>> GetRecentAsync(
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var from = DateTimeOffset.UtcNow.AddDays(-90).ToDb();

        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                $"SELECT {Columns} FROM sync_runs WHERE started_utc >= @from ORDER BY started_utc DESC LIMIT @limit",
                new Dictionary<string, object?>
                {
                    ["@from"] = from,
                    ["@limit"] = Math.Clamp(limit, 1, 200),
                }),
            cancellationToken).ConfigureAwait(false);

        return rows.Select(Map).ToList();
    }

    /// <summary>Returns the most recent run of a given kind, or <see langword="null"/>.</summary>
    public async Task<SyncRunRecord?> GetLastAsync(string kind, CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                $"SELECT {Columns} FROM sync_runs WHERE kind = @kind ORDER BY started_utc DESC LIMIT 1",
                new Dictionary<string, object?> { ["@kind"] = kind }),
            cancellationToken).ConfigureAwait(false);

        return rows.Count == 0 ? null : Map(rows[0]);
    }

    /// <summary>Deletes runs older than <paramref name="cutoffUtc"/>.</summary>
    public Task PruneAsync(DateTimeOffset cutoffUtc, CancellationToken cancellationToken = default) =>
        database.WriteAsync(
            db => db.ExecuteSQL("DELETE FROM sync_runs WHERE started_utc < @cutoff",
                new Dictionary<string, object?> { ["@cutoff"] = cutoffUtc.ToDb() }),
            cancellationToken).AsTask();

    private static string? Truncate(string? message) =>
        message is { Length: > 500 } ? message[..500] : message;

    private static SyncRunRecord Map(IReadOnlyDictionary<string, object> row) => new(
        Id: row.AsString("id") ?? string.Empty,
        Kind: row.AsString("kind") ?? "status",
        Vin: row.AsString("vin"),
        StartedUtc: row.AsDate("started_utc") ?? DateTimeOffset.UtcNow,
        FinishedUtc: row.AsDate("finished_utc"),
        Outcome: row.AsString("outcome") ?? "failed",
        Message: row.AsString("message"));
}
