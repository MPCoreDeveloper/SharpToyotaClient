using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>
/// Pins the batched write primitive itself, on a table the test creates for it.
/// </summary>
/// <remarks>
/// The repositories do **not** use <see cref="DashboardDatabase.WriteBatchAsync"/> yet: measured on SharpCoreDB
/// 2.3.21 the batch path does not honour <c>ON CONFLICT</c>, applies a batched <c>DELETE</c> after the batched
/// inserts, and hangs inside <c>ExecuteBatchSQLOptimized</c> on a second <c>INSERT OR REPLACE</c> of a row whose
/// nullable columns become <c>NULL</c> (all recorded in <c>docs/SHARPCOREDB-NATIVE.md</c> §7). What is proven —
/// and what this test protects — is the safe half: many plain inserts in one call, with values rendered by
/// <see cref="SqlLiteral"/>.
/// </remarks>
public sealed class BatchWriteTests
{
    [Fact]
    public async Task WriteBatchAsync_inserts_every_row_in_one_call()
    {
        await using var db = new TestDatabase();

        await db.Database.WriteAsync(database => database.ExecuteSQL(
            "CREATE TABLE batch_probe (id TEXT PRIMARY KEY, note TEXT, n INTEGER)"), TestContext.Current.CancellationToken);

        var statements = Enumerable.Range(1, 60)
            .Select(index => "INSERT INTO batch_probe (id, note, n) VALUES " +
                             SqlLiteral.Row($"row-{index}", $"O'Brien #{index}", index))
            .ToList();

        await db.Database.WriteBatchAsync(statements, TestContext.Current.CancellationToken);

        var rows = await db.Database.ReadAsync(
            database => database.ExecuteQuery("SELECT id, note, n FROM batch_probe ORDER BY n"),
            TestContext.Current.CancellationToken);

        Assert.Equal(60, rows.Count);
        Assert.Equal("row-1", rows[0]["id"]);
        Assert.Equal("O'Brien #1", rows[0]["note"]);
        Assert.Equal(60, Convert.ToInt32(rows[^1]["n"]));
    }
}
