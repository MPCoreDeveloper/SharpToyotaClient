using System.Globalization;
using System.Text.Json;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>
/// A trip as a fixed-length feature vector, so SharpCoreDB's vector engine can rank trips by
/// similarity without any external model: every dimension comes from data the car already reported.
/// </summary>
/// <param name="TripId">Trip.</param>
/// <param name="Vin">Vehicle.</param>
/// <param name="Vector">Normalised features, see <see cref="TripFeatureVector.Dimensions"/>.</param>
/// <param name="FeaturesJson">The raw features, so a match can be explained.</param>
/// <param name="ComputedUtc">When the vector was built.</param>
public sealed record TripEmbedding(
    string TripId,
    string Vin,
    float[] Vector,
    string FeaturesJson,
    DateTimeOffset ComputedUtc)
{
    /// <summary>The vector as the bracketed literal SharpCoreDB accepts in SQL.</summary>
    public string Literal => TripFeatureVector.ToLiteral(Vector);
}

/// <summary>Builds the trip feature vectors.</summary>
/// <remarks>
/// Dimensions (all bounded, cosine-friendly):
/// distance, duration, average speed, maximum speed, consumption, state-of-charge drop,
/// hour-of-day (sin, cos), weekday, start latitude, start longitude, driving bearing (sin, cos).
/// Similar trips therefore share length, pace, energy use, time of day and direction — which is what
/// an owner means by "trips like this one".
/// </remarks>
public static class TripFeatureVector
{
    /// <summary>Number of dimensions; must match the <c>VECTOR(n)</c> column.</summary>
    public const int Dimensions = 13;

    /// <summary>Builds the vector, or returns <see langword="null"/> when the trip lacks speed or position.</summary>
    /// <param name="trip">Stored trip.</param>
    /// <param name="energy">Derived energy for the trip, when available.</param>
    public static TripEmbedding? FromTrip(TripRecord trip, TripEnergyRecord? energy)
    {
        ArgumentNullException.ThrowIfNull(trip);

        if (trip.AvgSpeedKmh is not { } speed || trip.StartLat is not { } startLat || trip.StartLon is not { } startLon)
        {
            return null;
        }

        var bearing = trip.EndLat is { } endLat && trip.EndLon is { } endLon
            ? RouteMath.BearingDegrees(new GeoPoint(startLat, startLon), new GeoPoint(endLat, endLon))
            : 0;
        var radians = bearing * Math.PI / 180d;
        var hour = trip.StartedUtc.ToLocalTime().Hour + (trip.StartedUtc.ToLocalTime().Minute / 60d);
        var hourRadians = hour / 24d * 2 * Math.PI;

        var vector = new float[Dimensions];
        vector[0] = (float)(Math.Log10(1 + Math.Max(0, trip.DistanceKm)) / 3);           // 0..~1 for <=1000 km
        vector[1] = (float)Math.Min(1, trip.DurationMinutes / 240d);
        vector[2] = (float)Math.Min(1, speed / 130d);
        vector[3] = (float)Math.Min(1, (trip.MaxSpeedKmh ?? speed) / 160d);
        vector[4] = (float)Math.Min(1, (energy?.KwhPer100Km ?? 18) / 40d);
        vector[5] = (float)Math.Min(1, Math.Abs((energy?.StartSoc ?? 100) - (energy?.EndSoc ?? 100)) / 100d);
        vector[6] = (float)Math.Sin(hourRadians);
        vector[7] = (float)Math.Cos(hourRadians);
        vector[8] = (float)((int)trip.StartedUtc.ToLocalTime().DayOfWeek / 6d);
        vector[9] = (float)(startLat / 90d);
        vector[10] = (float)(startLon / 180d);
        vector[11] = (float)Math.Sin(radians);
        vector[12] = (float)Math.Cos(radians);

        var features = JsonSerializer.Serialize(new
        {
            distanceKm = Math.Round(trip.DistanceKm, 1),
            minutes = trip.DurationMinutes,
            avgSpeedKmh = Math.Round(speed, 1),
            consumption = energy?.KwhPer100Km,
            bearing = Math.Round(bearing, 0),
            startedUtc = trip.StartedUtc,
        });

        return new TripEmbedding(trip.TripId, trip.Vin, vector, features, DateTimeOffset.UtcNow);
    }

    /// <summary>Formats a vector as <c>[0.1,0.2,…]</c> with invariant decimals.</summary>
    /// <param name="vector">Vector to format.</param>
    public static string ToLiteral(IReadOnlyList<float> vector)
    {
        ArgumentNullException.ThrowIfNull(vector);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"[{string.Join(',', vector.Select(value => value.ToString("0.#####", CultureInfo.InvariantCulture)))}]");
    }

    /// <summary>Cosine similarity in the range -1..1; 1 means identical direction.</summary>
    /// <param name="left">First vector.</param>
    /// <param name="right">Second vector.</param>
    public static double Cosine(IReadOnlyList<float> left, IReadOnlyList<float> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        if (left.Count != right.Count || left.Count == 0)
        {
            return 0;
        }

        double dot = 0, leftNorm = 0, rightNorm = 0;
        for (var index = 0; index < left.Count; index++)
        {
            dot += left[index] * right[index];
            leftNorm += left[index] * left[index];
            rightNorm += right[index] * right[index];
        }

        return leftNorm <= 0 || rightNorm <= 0
            ? 0
            : dot / (Math.Sqrt(leftNorm) * Math.Sqrt(rightNorm));
    }
}
