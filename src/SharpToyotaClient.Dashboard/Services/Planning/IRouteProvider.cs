using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Services;

namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>A routing engine that turns way points into a <see cref="RoutePath"/>.</summary>
public interface IRouteProvider
{
    /// <summary>Canonical provider key, matching <see cref="PlanningProviders"/>.</summary>
    string Name { get; }

    /// <summary>False when the provider cannot be used (for example a missing API key).</summary>
    bool IsConfigured { get; }

    /// <summary>Profile the provider uses for a car.</summary>
    string Profile { get; }

    /// <summary>Calculates the route through the given way points, in order.</summary>
    /// <param name="waypoints">At least an origin and a destination.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="RoutingException">The provider failed or returned no usable route.</exception>
    Task<RoutePath> GetRouteAsync(
        IReadOnlyList<GeoPoint> waypoints,
        CancellationToken cancellationToken = default);
}

/// <summary>Availability of one provider, as reported by <c>GET /api/planning/providers</c>.</summary>
/// <param name="Key">Canonical provider key.</param>
/// <param name="Configured">True when the provider can be used with the current configuration.</param>
/// <param name="RequiresApiKey">True when the provider needs an API key.</param>
public sealed record PlanningProviderStatus(string Key, bool Configured, bool RequiresApiKey);

/// <summary>Resolves the configured provider and reports which providers are usable.</summary>
public sealed class RoutingProviderRegistry(
    IEnumerable<IRouteProvider> providers,
    IOptions<PlanningOptions> options)
{
    private readonly IReadOnlyList<IRouteProvider> _providers = providers.ToList();

    /// <summary>The configured provider key, or <see langword="null"/> when the planner is off.</summary>
    public string? ActiveKey => options.Value.ActiveProvider;

    /// <summary>Resolves a provider by key, falling back to the configured one.</summary>
    /// <param name="requested">Optional provider override from the request.</param>
    /// <returns>The provider, or <see langword="null"/> when it is unknown, disabled or unusable.</returns>
    public IRouteProvider? Resolve(string? requested)
    {
        var key = string.IsNullOrWhiteSpace(requested) ? ActiveKey : PlanningProviders.Normalize(requested);
        if (key is null)
        {
            return null;
        }

        var provider = _providers.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, key, StringComparison.OrdinalIgnoreCase));

        return provider is { IsConfigured: true } ? provider : null;
    }

    /// <summary>Status of every known provider, for the API and the future UI.</summary>
    public IReadOnlyList<PlanningProviderStatus> Status() =>
        PlanningProviders.All
            .Select(info => new PlanningProviderStatus(
                info.Key,
                _providers.Any(provider =>
                    string.Equals(provider.Name, info.Key, StringComparison.OrdinalIgnoreCase) &&
                    provider.IsConfigured),
                info.RequiresApiKey))
            .ToList();
}

/// <summary>Geometry helpers the planner needs on top of <see cref="RouteGeometry"/>.</summary>
internal static class RouteMath
{
    /// <summary>Initial great-circle bearing from one position to another, in degrees (0 = north).</summary>
    /// <param name="from">Start position.</param>
    /// <param name="to">End position.</param>
    internal static double BearingDegrees(GeoPoint from, GeoPoint to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        var lat1 = from.Latitude * Math.PI / 180d;
        var lat2 = to.Latitude * Math.PI / 180d;
        var deltaLon = (to.Longitude - from.Longitude) * Math.PI / 180d;

        var y = Math.Sin(deltaLon) * Math.Cos(lat2);
        var x = (Math.Cos(lat1) * Math.Sin(lat2)) - (Math.Sin(lat1) * Math.Cos(lat2) * Math.Cos(deltaLon));

        var degrees = Math.Atan2(y, x) * 180d / Math.PI;
        return degrees < 0 ? degrees + 360d : degrees;
    }

    /// <summary>Keeps at most <paramref name="maxPoints"/> positions, evenly spread over the route.</summary>
    /// <param name="points">Full geometry.</param>
    /// <param name="maxPoints">Upper bound for the response payload.</param>
    internal static IReadOnlyList<GeoPoint> Downsample(IReadOnlyList<GeoPoint> points, int maxPoints)
    {
        ArgumentNullException.ThrowIfNull(points);

        if (maxPoints < 2 || points.Count <= maxPoints)
        {
            return points;
        }

        var result = new List<GeoPoint>(maxPoints);
        var step = (points.Count - 1) / (double)(maxPoints - 1);
        for (var index = 0; index < maxPoints; index++)
        {
            result.Add(points[(int)Math.Round(index * step)]);
        }

        return result;
    }

    /// <summary>
    /// Builds segments from the geometry alone, spreading distance and duration proportionally. Used by
    /// providers that report no per-way information (OpenRouteService) and as a fallback when the
    /// per-way rows of a provider are missing.
    /// </summary>
    /// <param name="geometry">Route positions, in order.</param>
    /// <param name="distanceKm">Authoritative total distance.</param>
    /// <param name="durationMinutes">Authoritative total duration.</param>
    internal static IReadOnlyList<RouteSegment> SegmentsFromGeometry(
        IReadOnlyList<GeoPoint> geometry,
        double distanceKm,
        double durationMinutes)
    {
        ArgumentNullException.ThrowIfNull(geometry);

        if (geometry.Count < 2)
        {
            return [];
        }

        var spans = new double[geometry.Count - 1];
        for (var index = 1; index < geometry.Count; index++)
        {
            spans[index - 1] = RouteGeometry.DistanceKm(
                geometry[index - 1].Latitude,
                geometry[index - 1].Longitude,
                geometry[index].Latitude,
                geometry[index].Longitude);
        }

        var total = spans.Sum();
        var segments = new List<RouteSegment>(spans.Length);
        for (var index = 0; index < spans.Length; index++)
        {
            var share = total > 0 ? spans[index] / total : 1d / spans.Length;
            var from = geometry[index];
            var to = geometry[index + 1];

            var climb = 0d;
            var descent = 0d;
            if (from.ElevationM is { } start && to.ElevationM is { } end)
            {
                var delta = end - start;
                climb = Math.Max(0, delta);
                descent = Math.Max(0, -delta);
            }

            segments.Add(new RouteSegment(
                distanceKm * share,
                durationMinutes * share,
                null,
                null,
                climb,
                descent,
                BearingDegrees(from, to),
                from));
        }

        return segments;
    }
}
