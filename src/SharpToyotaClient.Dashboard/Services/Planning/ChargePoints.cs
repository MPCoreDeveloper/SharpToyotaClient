namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>A public charging station found near the route.</summary>
/// <param name="Id">Stable id from the source (OSM id or OCM id).</param>
/// <param name="Name">Display name, may be empty.</param>
/// <param name="Latitude">Latitude in degrees.</param>
/// <param name="Longitude">Longitude in degrees.</param>
/// <param name="PowerKw">Highest usable power at the station.</param>
/// <param name="IsDc">True when the station offers DC (CCS/CHAdeMO).</param>
/// <param name="Connector">Connector summary, e.g. <c>ccs</c> or <c>type2</c>.</param>
/// <param name="Source">Data source, e.g. <c>osm</c> or <c>ocm</c>.</param>
public sealed record ChargePoint(
    string Id,
    string Name,
    double Latitude,
    double Longitude,
    double PowerKw,
    bool IsDc,
    string? Connector,
    string Source)
{
    /// <summary>Offset along the route in km, filled in by <see cref="ChargePointMatcher"/>.</summary>
    public double? AlongKm { get; init; }

    /// <summary>Lateral distance to the route in km, filled in by <see cref="ChargePointMatcher"/>.</summary>
    public double? OffsetKm { get; init; }
}

/// <summary>A source of charging stations along a route.</summary>
public interface IChargePointSource
{
    /// <summary>Source key, e.g. <c>overpass</c>.</summary>
    string Name { get; }

    /// <summary>False when the source cannot be used (for example a missing API key).</summary>
    bool IsConfigured { get; }

    /// <summary>Returns candidates near the route; the corridor filter runs afterwards.</summary>
    /// <param name="path">The route to search around.</param>
    /// <param name="corridorKm">Lateral search radius in km.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<ChargePoint>> FindAlongAsync(
        RoutePath path,
        double corridorKm,
        CancellationToken cancellationToken = default);
}

/// <summary>Maps candidates onto the route and drops everything outside the corridor.</summary>
public static class ChargePointMatcher
{
    /// <summary>
    /// Projects each candidate onto the nearest route vertex, keeps the ones within
    /// <paramref name="corridorKm"/> of the line and sorts them by distance from the start.
    /// </summary>
    /// <param name="candidates">Stations returned by a source.</param>
    /// <param name="path">The route they were searched around.</param>
    /// <param name="corridorKm">Largest allowed lateral distance.</param>
    public static IReadOnlyList<ChargePoint> Align(
        IReadOnlyList<ChargePoint> candidates,
        RoutePath path,
        double corridorKm)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(path);

        if (candidates.Count == 0 || path.Geometry.Count < 2)
        {
            return [];
        }

        var cumulative = Cumulative(path.Geometry);
        var total = cumulative[^1];
        if (total <= 0)
        {
            return [];
        }

        var aligned = new List<ChargePoint>(candidates.Count);
        foreach (var candidate in candidates)
        {
            var bestIndex = -1;
            var bestDistance = double.MaxValue;
            for (var index = 0; index < path.Geometry.Count; index++)
            {
                var distance = RouteGeometry.DistanceKm(
                    path.Geometry[index].Latitude,
                    path.Geometry[index].Longitude,
                    candidate.Latitude,
                    candidate.Longitude);

                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestIndex = index;
                }
            }

            if (bestIndex < 0 || bestDistance > corridorKm)
            {
                continue;
            }

            var along = cumulative[bestIndex];
            if (along is <= 0.5 || along >= total - 0.5)
            {
                continue;
            }

            aligned.Add(candidate with
            {
                AlongKm = Math.Round(along, 1),
                OffsetKm = Math.Round(bestDistance, 2),
            });
        }

        return aligned
            .GroupBy(point => point.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(point => point.AlongKm)
            .ToList();
    }

    /// <summary>Cumulative route distance per geometry point, in km.</summary>
    /// <param name="geometry">Route points.</param>
    internal static double[] Cumulative(IReadOnlyList<GeoPoint> geometry)
    {
        ArgumentNullException.ThrowIfNull(geometry);

        var cumulative = new double[geometry.Count];
        for (var index = 1; index < geometry.Count; index++)
        {
            cumulative[index] = cumulative[index - 1] + RouteGeometry.DistanceKm(
                geometry[index - 1].Latitude,
                geometry[index - 1].Longitude,
                geometry[index].Latitude,
                geometry[index].Longitude);
        }

        return cumulative;
    }
}

