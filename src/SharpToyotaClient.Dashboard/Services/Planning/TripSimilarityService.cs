using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>A trip and how much it looks like the trip it was compared against.</summary>
/// <param name="Trip">The matching trip.</param>
/// <param name="Similarity">Cosine similarity, 0..1 (1 = identical feature direction).</param>
public sealed record SimilarTrip(TripRecord Trip, double Similarity);

/// <summary>
/// Answers "which past trips look like this one?" with SharpCoreDB's vector engine.
/// </summary>
/// <remarks>
/// The vectors are built from the car's own numbers (distance, pace, consumption, time of day,
/// direction), so the feature works offline and without an embedding model. The engine returns the
/// ranked ids; the similarity score is recomputed here because a distance projected through SQL is not
/// reliable in SharpCoreDB 2.3.21 (issue #1056).
/// </remarks>
public sealed class TripSimilarityService(
    TripRepository trips,
    EnergyRepository energy,
    TripVectorRepository vectors)
{
    /// <summary>How far back trips are indexed; matches the analytics window used elsewhere.</summary>
    public const int WindowDays = 180;

    /// <summary>Upper bound on the rows the engine ranks before the vehicle filter is applied.</summary>
    private const int RankBudget = 200;

    /// <summary>Builds or refreshes the vectors of one vehicle and ensures the HNSW index exists.</summary>
    /// <param name="vin">Vehicle.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Number of vectors written and whether the index is available.</returns>
    public async Task<(int Vectors, bool Indexed)> RefreshAsync(
        string vin,
        CancellationToken cancellationToken = default)
    {
        var to = DateTimeOffset.UtcNow;
        var from = to.AddDays(-WindowDays);
        var tripsInWindow = await trips.QueryAllAsync(vin, from, to, cancellationToken).ConfigureAwait(false);
        var energyRows = await energy.GetTripEnergyAsync(vin, from, to, cancellationToken).ConfigureAwait(false);
        var energyByTrip = energyRows.ToDictionary(row => row.TripId, StringComparer.Ordinal);

        var embeddings = tripsInWindow
            .Select(trip => TripFeatureVector.FromTrip(trip, energyByTrip.GetValueOrDefault(trip.TripId)))
            .OfType<TripEmbedding>()
            .ToList();

        var written = await vectors.UpsertManyAsync(embeddings, cancellationToken).ConfigureAwait(false);
        var indexed = await vectors.EnsureVectorIndexAsync(cancellationToken).ConfigureAwait(false);
        return (written, indexed);
    }

    /// <summary>Returns the trips that most resemble <paramref name="tripId"/>.</summary>
    /// <param name="vin">Vehicle that owns the trip.</param>
    /// <param name="tripId">Trip to compare against.</param>
    /// <param name="limit">Maximum number of neighbours.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task<IReadOnlyList<SimilarTrip>> FindSimilarAsync(
        string vin,
        string tripId,
        int limit = 5,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vin);
        ArgumentException.ThrowIfNullOrWhiteSpace(tripId);

        var to = DateTimeOffset.UtcNow;
        var from = to.AddDays(-WindowDays);
        var tripsInWindow = await trips.QueryAllAsync(vin, from, to, cancellationToken).ConfigureAwait(false);
        var source = tripsInWindow.FirstOrDefault(trip => trip.TripId == tripId)
                     ?? throw new ArgumentException($"Trip {tripId} is not in the last {WindowDays} days.", nameof(tripId));

        var energyRows = await energy.GetTripEnergyAsync(vin, from, to, cancellationToken).ConfigureAwait(false);
        var energyByTrip = energyRows.ToDictionary(row => row.TripId, StringComparer.Ordinal);
        var query = TripFeatureVector.FromTrip(source, energyByTrip.GetValueOrDefault(source.TripId))
                    ?? throw new ArgumentException(
                        $"Trip {tripId} has no speed or position, so it cannot be compared.", nameof(tripId));

        // The index is what makes the ranking real; without it the scan path returns rows unordered.
        await vectors.EnsureVectorIndexAsync(cancellationToken).ConfigureAwait(false);

        var ranked = await vectors.RankAsync(
            query.Literal,
            Math.Clamp(limit * 20, 50, RankBudget),
            cancellationToken).ConfigureAwait(false);

        var byId = tripsInWindow.ToDictionary(trip => trip.TripId, StringComparer.Ordinal);
        var results = new List<SimilarTrip>(limit);
        foreach (var id in ranked)
        {
            if (id == tripId || !byId.TryGetValue(id, out var candidate))
            {
                continue;
            }

            var vector = TripFeatureVector.FromTrip(candidate, energyByTrip.GetValueOrDefault(id));
            if (vector is null)
            {
                continue;
            }

            results.Add(new SimilarTrip(candidate, Math.Round(TripFeatureVector.Cosine(query.Vector, vector.Vector), 4)));
            if (results.Count >= limit)
            {
                break;
            }
        }

        return results;
    }
}
