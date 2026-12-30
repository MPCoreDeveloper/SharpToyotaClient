using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services.Planning;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>
/// Covers the trip feature vectors and the SharpCoreDB vector ranking they feed. These tests run
/// against a real encrypted database file, so they also pin the engine behaviour this feature relies on
/// (<c>VECTOR(n)</c> columns, <c>CREATE VECTOR INDEX … USING HNSW</c>, <c>ORDER BY vec_distance_cosine</c>).
/// </summary>
public sealed class TripVectorTests
{
    private static TripRecord Trip(
        string id,
        double distanceKm,
        int minutes,
        double avgSpeed,
        DateTimeOffset? started = null) =>
        new()
        {
            TripId = id,
            Vin = "VIN1",
            StartedUtc = started ?? DateTimeOffset.UtcNow.AddDays(-2),
            EndedUtc = (started ?? DateTimeOffset.UtcNow.AddDays(-2)).AddMinutes(minutes),
            DistanceKm = distanceKm,
            DurationMinutes = minutes,
            AvgSpeedKmh = avgSpeed,
            MaxSpeedKmh = avgSpeed * 1.3,
            StartLat = 52.1,
            StartLon = 5.2,
            EndLat = 51.9,
            EndLon = 4.5,
            SyncedUtc = DateTimeOffset.UtcNow,
        };

    private static float[] Vector(float x, float y, float z = 0)
    {
        var vector = new float[TripFeatureVector.Dimensions];
        vector[0] = x;
        vector[1] = y;
        vector[2] = z;
        return vector;
    }

    [Fact]
    public void Embedding_is_deterministic_bounded_and_thirteen_dimensional()
    {
        var trip = Trip("t1", 120, 90, 80);
        var energy = new TripEnergyRecord("t1", "VIN1", trip.StartedUtc, 120, 25, 20.8, 90, 70, "soc", DateTimeOffset.UtcNow);

        var first = TripFeatureVector.FromTrip(trip, energy);
        var second = TripFeatureVector.FromTrip(trip, energy);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(TripFeatureVector.Dimensions, first.Vector.Length);
        Assert.Equal(first.Vector, second.Vector);
        Assert.All(first.Vector, value => Assert.InRange(value, -1f, 1f));
        Assert.StartsWith("[", first.Literal);
        Assert.EndsWith("]", first.Literal);
        Assert.Contains("distanceKm", first.FeaturesJson);
    }

    [Fact]
    public void Embedding_skips_trips_without_speed_or_position()
    {
        var noSpeed = Trip("t1", 10, 15, 0) with { AvgSpeedKmh = null };
        var noPosition = Trip("t2", 10, 15, 40) with { StartLat = null };

        Assert.Null(TripFeatureVector.FromTrip(noSpeed, null));
        Assert.Null(TripFeatureVector.FromTrip(noPosition, null));
    }

    [Fact]
    public void Cosine_is_one_for_identical_vectors_and_zero_for_orthogonal_ones()
    {
        float[] left = [1, 0, 0];
        float[] right = [0, 1, 0];

        Assert.Equal(1, TripFeatureVector.Cosine(left, left), 6);
        Assert.Equal(0, TripFeatureVector.Cosine(left, right), 6);
        Assert.Equal(0, TripFeatureVector.Cosine(left, [0, 0, 1]), 6);
    }

    [Fact]
    public async Task Repository_ranks_vectors_with_the_sql_distance_from_the_hnsw_index()
    {
        await using var db = new TestDatabase();
        var vectors = new TripVectorRepository(db.Database);
        var north = Vector(1, 0);
        var east = Vector(0, 1);
        var northEast = Vector(0.7071f, 0.7071f);

        await vectors.UpsertManyAsync(
        [
            new TripEmbedding("north", "VIN1", north, "{}", DateTimeOffset.UtcNow),
            new TripEmbedding("east", "VIN1", east, "{}", DateTimeOffset.UtcNow),
            new TripEmbedding("north-east", "VIN1", northEast, "{}", DateTimeOffset.UtcNow),
        ]);

        Assert.Equal(3, await vectors.CountAsync("VIN1"));

        var ranked = await vectors.RankAsync(TripFeatureVector.ToLiteral(north), 3);

        Assert.Equal(["north", "north-east", "east"], ranked.Select(match => match.TripId));
        Assert.Equal(0, ranked[0].Distance, 5);
        Assert.Equal(1d - TripFeatureVector.Cosine(north, northEast), ranked[1].Distance, 4);
        Assert.Equal(1, ranked[2].Distance, 5);
    }

    [Fact]
    public async Task Schema_index_on_the_empty_table_uses_declared_dimensions_and_follows_writes()
    {
        await using var db = new TestDatabase();
        var vectors = new TripVectorRepository(db.Database);

        var catalog = await db.Database.ReadAsync(
            database => database.ExecuteQuery(
                "SELECT index_name, index_type FROM information_schema.indexes WHERE table_name = 'trip_vectors'"));
        Assert.Contains(catalog, row =>
            row.AsString("index_name") == TripVectorRepository.VectorIndexName &&
            string.Equals(row.AsString("index_type"), "HNSW", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, await vectors.CountAsync());
        Assert.True(await vectors.EnsureVectorIndexAsync());

        var north = Vector(1, 0);
        await vectors.UpsertManyAsync(
        [
            new TripEmbedding("north", "VIN1", north, "{}", DateTimeOffset.UtcNow),
            new TripEmbedding("east", "VIN1", Vector(0, 1), "{}", DateTimeOffset.UtcNow),
            new TripEmbedding("north-east", "VIN1", Vector(0.7071f, 0.7071f), "{}", DateTimeOffset.UtcNow),
        ]);

        var ranked = await vectors.RankAsync(TripFeatureVector.ToLiteral(north), 3);
        Assert.Equal(["north", "north-east", "east"], ranked.Select(match => match.TripId));

        // An upsert and a delete after the index was built must stay visible to the live index.
        await vectors.UpsertManyAsync(
        [
            new TripEmbedding("east", "VIN1", Vector(0.9f, 0.1f), "{}", DateTimeOffset.UtcNow),
        ]);
        await vectors.DeleteAsync("north-east");

        ranked = await vectors.RankAsync(TripFeatureVector.ToLiteral(north), 3);
        Assert.Equal(["north", "east"], ranked.Select(match => match.TripId));
    }

    [Fact]
    public async Task Empty_vector_column_index_uses_declared_dimension_and_projects_distance()
    {
        await using var db = new TestDatabase();
        await db.Database.WriteAsync(database =>
        {
            database.ExecuteSQL("CREATE TABLE probe_vectors (id TEXT PRIMARY KEY, embedding VECTOR(3))");
            database.ExecuteSQL("CREATE VECTOR INDEX ix_probe_embedding ON probe_vectors (embedding) USING HNSW");
            database.ExecuteSQL("INSERT INTO probe_vectors (id, embedding) VALUES ('north', '[1,0,0]')");
            database.ExecuteSQL("INSERT INTO probe_vectors (id, embedding) VALUES ('east', '[0,1,0]')");
            database.ExecuteSQL("INSERT INTO probe_vectors (id, embedding) VALUES ('north-east', '[0.7071,0.7071,0]')");
        });

        var rows = await db.Database.ReadAsync(database => database.ExecuteQuery(
            "SELECT id, vec_distance_cosine(embedding, '[1,0,0]') AS d FROM probe_vectors " +
            "ORDER BY vec_distance_cosine(embedding, '[1,0,0]') LIMIT 3"));

        Assert.Equal(["north", "north-east", "east"], rows.Select(row => row.AsString("id")));
        Assert.Equal(0, rows[0].AsDouble("d")!.Value, 5);
        Assert.Equal(1 - 0.70710678, rows[1].AsDouble("d")!.Value, 4);
        Assert.Equal(1, rows[2].AsDouble("d")!.Value, 5);
    }

    [Fact]
    public async Task Repository_stores_the_declared_thirteen_dimensions()
    {
        await using var db = new TestDatabase();
        var vectors = new TripVectorRepository(db.Database);
        var embedding = TripFeatureVector.FromTrip(Trip("t1", 80, 60, 70), null);

        Assert.NotNull(embedding);
        await vectors.UpsertManyAsync([embedding]);
        await vectors.EnsureVectorIndexAsync();

        var ranked = await vectors.RankAsync(embedding.Literal, 1);

        Assert.Equal(["t1"], ranked.Select(match => match.TripId));
    }

    [Fact]
    public async Task Similarity_service_returns_lookalike_trips_without_the_source()
    {
        await using var db = new TestDatabase();
        var trips = new TripRepository(db.Database);
        var now = DateTimeOffset.UtcNow;

        await trips.UpsertManyAsync("VIN1",
        [
            Trip("motorway", 180, 120, 90, now.AddDays(-1)),
            Trip("motorway-lookalike", 175, 118, 89, now.AddDays(-10)),
            Trip("city-hop", 6, 18, 20, now.AddDays(-3)),
            Trip("school-run", 4, 14, 17, now.AddDays(-4)),
        ]);

        var similarity = new TripSimilarityService(
            trips,
            new EnergyRepository(db.Database),
            new TripVectorRepository(db.Database));

        var (count, indexed) = await similarity.RefreshAsync("VIN1");
        Assert.Equal(4, count);
        Assert.True(indexed);

        var matches = await similarity.FindSimilarAsync("VIN1", "motorway", 2);

        Assert.Equal(2, matches.Count);
        Assert.Equal("motorway-lookalike", matches[0].Trip.TripId);
        Assert.DoesNotContain(matches, match => match.Trip.TripId == "motorway");
        Assert.True(matches[0].Similarity >= matches[1].Similarity);
        Assert.InRange(matches[0].Similarity, 0.9, 1.0);
    }

    [Fact]
    public async Task Similarity_service_rejects_an_unknown_or_unusable_trip()
    {
        await using var db = new TestDatabase();
        var trips = new TripRepository(db.Database);
        await trips.UpsertManyAsync("VIN1", [Trip("known", 20, 30, 40)]);

        var similarity = new TripSimilarityService(
            trips,
            new EnergyRepository(db.Database),
            new TripVectorRepository(db.Database));

        await Assert.ThrowsAsync<ArgumentException>(() => similarity.FindSimilarAsync("VIN1", "missing"));
    }
}
