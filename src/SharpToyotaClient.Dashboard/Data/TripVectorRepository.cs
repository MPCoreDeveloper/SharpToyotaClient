using System.Globalization;

namespace SharpToyotaClient.Dashboard.Data;

/// <summary>Stores trip feature vectors and ranks them with SharpCoreDB's vector engine.</summary>
/// <remarks>
/// The ranking query is deliberately <c>ORDER BY vec_distance_cosine(embedding, '…') LIMIT n</c>
/// without a <c>WHERE</c>: that is the shape the vector optimizer rewrites to an HNSW top-k search.
/// A filtered query falls back to a scan that returns rows unordered, so the vehicle filter is
/// applied by the caller instead (<c>vin</c> is stored on the row for that join).
/// </remarks>
public sealed class TripVectorRepository(DashboardDatabase database)
{
    /// <summary>Name of the HNSW index; unique per database, so the name doubles as its guard.</summary>
    public const string VectorIndexName = "ix_trip_vectors_embedding";

    private const string UpsertSql = """
        INSERT INTO trip_vectors (trip_id, vin, embedding, features_json, computed_utc)
        VALUES (@trip_id, @vin, @embedding, @features, @computed)
        ON CONFLICT (trip_id) DO UPDATE SET
            vin = excluded.vin,
            embedding = excluded.embedding,
            features_json = excluded.features_json,
            computed_utc = excluded.computed_utc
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
    /// Creates the HNSW index once the table holds vectors. The engine guesses the dimension on an
    /// empty table (it falls back to 1536), which then rejects every 13-dimension query, so the index
    /// is built after the first batch instead of in the schema (SharpCoreDB issue #1056).
    /// </summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns><see langword="true"/> when an index exists afterwards.</returns>
    public async Task<bool> EnsureVectorIndexAsync(CancellationToken cancellationToken = default)
    {
        return await database.WriteAsync(db =>
        {
            var catalog = db.ExecuteQuery("SELECT name FROM sqlite_master");
            if (catalog.Any(row => string.Equals(
                    row.AsString("name"),
                    VectorIndexName,
                    StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            var total = db.ExecuteQuery("SELECT COUNT(*) AS total FROM trip_vectors")
                .Select(row => row.AsInt("total") ?? 0)
                .FirstOrDefault();

            if (total <= 0)
            {
                return false;
            }

            // CREATE VECTOR INDEX has no IF NOT EXISTS form, hence the catalogue check above.
            db.ExecuteSQL(
                $"CREATE VECTOR INDEX {VectorIndexName} ON trip_vectors (embedding) USING HNSW");
            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Ranks stored vectors against a query vector and returns the nearest trip ids first.</summary>
    /// <param name="vectorLiteral">Query vector, formatted by <c>TripFeatureVector.ToLiteral</c>.</param>
    /// <param name="limit">How many neighbours to return.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task<IReadOnlyList<string>> RankAsync(
        string vectorLiteral,
        int limit,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vectorLiteral);
        var rows = await database.ReadAsync(
            db => db.ExecuteQuery(
                "SELECT trip_id FROM trip_vectors ORDER BY vec_distance_cosine(embedding, '" +
                vectorLiteral + "') LIMIT " + Math.Clamp(limit, 1, 500).ToString(CultureInfo.InvariantCulture)),
            cancellationToken).ConfigureAwait(false);

        return rows.Select(row => row.AsString("trip_id")).OfType<string>().ToList();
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
