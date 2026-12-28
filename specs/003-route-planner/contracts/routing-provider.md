# Contract: routing provider

**Feature**: 003-route-planner (phase 1)

```csharp
public interface IRouteProvider
{
    string Name { get; }                 // "brouter" | "openrouteservice"
    bool IsConfigured { get; }           // false without an API key when one is required
    string Profile { get; }              // provider profile actually used
    Task<RoutePath> GetRouteAsync(       // throws RoutingException on failure
        IReadOnlyList<GeoPoint> waypoints,
        CancellationToken cancellationToken = default);
}
```

## Shared rules

- 2..7 waypoints (origin, ≤5 via, destination); the caller validates coordinates.
- `RoutePath.Segments` must be non-empty and `DistanceKm > 0`; otherwise the provider throws
  `RoutingException` ("no route").
- Geometry is optional per point elevation; when a provider has no elevation the model treats it as
  unknown instead of zero.
- HTTP failures surface as `RoutingException` with a human-readable reason; the endpoint maps them to
  `routing_unavailable`. Nothing is retried inside the provider (the plan is interactive).
- The provider never logs the API key and never includes it in an exception message.

## BRouter (`brouter`)

```
GET {base}/brouter?lonlats={lon,lat|lon,lat|...}&profile={profile}&alternativeidx=0&format=geojson
```

`properties.messages` is parsed by header name (not by index). BRouter scales both coordinates in its
message rows by 1e6 (`-1363635` = −1.363635), while `geometry.coordinates` already carries degrees:

| Column | Use |
|--------|-----|
| `Distance` | segment distance in metres |
| `Elevation` | point elevation (fallback: geometry altitude) |
| `WayTags` | `maxspeed=…`, `highway=…` → `SpeedLimitKmh`, `RoadClass` |
| `Time` | cumulative seconds → per-segment duration |

`properties["track-length"]` and `properties["total-time"]` are the authoritative totals; when the
message rows disagree with them the totals win and the per-segment values are scaled. Missing
messages → segments are derived from the geometry with distance-proportional time.

## OpenRouteService (`openrouteservice`)

```
POST https://api.openrouteservice.org/v2/directions/{profile}/geojson
Authorization: {key}
{ "coordinates": [[lon,lat],[lon,lat]], "elevation": true, "instructions": false }
```

`features[0].geometry.coordinates` = `[lon, lat, alt]`, `properties.summary.distance` (m) and
`properties.summary.duration` (s). ORS has no per-way speed limits in this mode, so segments get
`SpeedLimitKmh = null` and a distance-proportional duration; the model then relies on the measured
speed curve only. This is why BRouter is the default.
