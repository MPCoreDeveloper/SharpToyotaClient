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
    public async Task Repository_ranks_vectors_with_the_hnsw_index()
    {
        await using var db = new TestDatabase();
        var vectors = new TripVectorRepository(db.Database);

        await vectors.UpsertManyAsync(
        [
            new TripEmbedding("north", "VIN1", [1, 0, 0], "{}", DateTimeOffset.UtcNow),
            new TripEmbedding("east", "VIN1", [0, 1, 0], "{}", DateTimeOffset.UtcNow),
            new TripEmbedding("north-east", "VIN1", [0.7071f, 0.7071f, 0], "{}", DateTimeOffset.UtcNow),
        ]);

        Assert.True(await vectors.EnsureVectorIndexAsync());
        Assert.Equal(3, await vectors.CountAsync("VIN1"));

        var ranked = await vectors.RankAsync(TripFeatureVector.ToLiteral([1, 0, 0]), 3);

        Assert.Equal(["north", "north-east", "east"], ranked);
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

        Assert.Equal(["t1"], ranked);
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
