using System.Globalization;

namespace SharpToyotaClient.Dashboard.Data;

/// <summary>A stored trip vector ranked against a query, with the cosine distance computed by the engine.</summary>
/// <param name="TripId">Ranked trip.</param>
/// <param name="Distance">Cosine distance (<c>1 - cosine similarity</c>), smallest first.</param>
public sealed record RankedTripVector(string TripId, double Distance);

/// <summary>Stores trip feature vectors and ranks them with SharpCoreDB's vector engine.</summary>
/// <remarks>
/// The ranking query is deliberately <c>ORDER BY vec_distance_cosine(embedding, '…') LIMIT n</c>
/// without a <c>WHERE</c>: that is the shape the vector optimizer rewrites to an HNSW top-k search.
/// HNSW has no filtered search, so the vehicle filter is applied by the caller instead
/// (<c>vin</c> is stored on the row for that join).
/// </remarks>
public sealed class TripVectorRepository(DashboardDatabase database)
{
    /// <summary>Name of the HNSW index declared by the schema.</summary>
    public const string VectorIndexName = "ix_trip_vectors_embedding";

    // SharpCoreDB 2.3.22 rejects ON CONFLICT DO UPDATE on a VECTOR column (it tries to parse the
    // existing Single[] as a VECTOR literal). INSERT OR REPLACE upserts a row with the same primary
    // key and keeps the live HNSW index in step via its delete+insert notification.
    private const string UpsertSql = """
        INSERT OR REPLACE INTO trip_vectors (trip_id, vin, embedding, features_json, computed_utc)
        VALUES (@trip_id, @vin, @embedding, @features, @computed)
        """;

    /// <summary>Inserts or updates vectors by <c>trip_id</c>, so a re-index is idempotent.</summary>
    /// <param name="embeddings">Vectors to store.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task<int> UpsertManyAsync(
        IReadOnlyList<Services.Planning.TripEmbedding> embeddings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(embeddings);

        if (embeddings.Count == 0)
        {
            return 0;
        }

        return await database.WriteAsync(db =>
        {
            foreach (var embedding in embeddings)
            {
                db.ExecuteSQL(UpsertSql, new Dictionary<string, object?>
                {
                    ["@trip_id"] = embedding.TripId,
                    ["@vin"] = embedding.Vin,
                    ["@embedding"] = embedding.Literal,
                    ["@features"] = embedding.FeaturesJson,
                    ["@computed"] = embedding.ComputedUtc.ToDb(),
                });
            }

            return embeddings.Count;
        }, cancellationToken).ConfigureAwait(false);
    }


    /// <summary>
    /// Ensures the HNSW index exists via SharpCoreDB's idempotent vector-index DDL. SharpCoreDB
    /// 2.3.22 uses the declared <c>VECTOR(13)</c> dimension even on an empty table, so creating the
    /// index before any vectors are written is safe (issue #1056, findings 2 and 3).
    /// </summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns><see langword="true"/> when the index exists afterwards.</returns>
    public async Task<bool> EnsureVectorIndexAsync(CancellationToken cancellationToken = default)
    {
        return await database.WriteAsync(db =>
        {
            db.ExecuteSQL(
                $"CREATE VECTOR INDEX IF NOT EXISTS {VectorIndexName} ON trip_vectors (embedding) USING HNSW");
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Ranks stored vectors against a query vector and returns the nearest trips first.</summary>
    /// <param name="vectorLiteral">Query vector, formatted by <c>TripFeatureVector.ToLiteral</c>.</param>
    /// <param name="limit">How many neighbours to return.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task<IReadOnlyList<RankedTripVector>> RankAsync(
        string vectorLiteral,
        int limit,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vectorLiteral);
        var sql =
            "SELECT trip_id, vec_distance_cosine(embedding, '" + vectorLiteral + "') AS distance " +
            "FROM trip_vectors ORDER BY vec_distance_cosine(embedding, '" + vectorLiteral + "') LIMIT " +
            Math.Clamp(limit, 1, 500).ToString(CultureInfo.InvariantCulture);
        var rows = await database.ReadAsync(db => db.ExecuteQuery(sql), cancellationToken).ConfigureAwait(false);

        return rows
            .Select(row => new RankedTripVector(
                row.AsString("trip_id") ?? string.Empty,
                row.AsDouble("distance") ?? double.NaN))
            .Where(row => row.TripId.Length > 0 && !double.IsNaN(row.Distance))
            .ToList();
    }

    /// <summary>Number of stored vectors, optionally for one vehicle.</summary>
    /// <param name="vin">Vehicle, or <see langword="null"/> for all.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task<int> CountAsync(string? vin = null, CancellationToken cancellationToken = default)
    {
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                "SELECT COUNT(*) AS total FROM trip_vectors" + (vin is null ? string.Empty : " WHERE vin = @vin"),
                vin is null
                    ? null
                    : new Dictionary<string, object?> { ["@vin"] = vin }),
            cancellationToken).ConfigureAwait(false);

        return rows.Select(row => row.AsInt("total") ?? 0).FirstOrDefault();
    }

    /// <summary>Removes the vector of a trip (used when a trip is dropped by retention).</summary>
    /// <param name="tripId">Trip to forget.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public Task DeleteAsync(string tripId, CancellationToken cancellationToken = default) =>
        database.WriteAsync(
            db => db.ExecuteSQL(
                "DELETE FROM trip_vectors WHERE trip_id = @trip_id",
                new Dictionary<string, object?> { ["@trip_id"] = tripId }),
            cancellationToken).AsTask();
}
