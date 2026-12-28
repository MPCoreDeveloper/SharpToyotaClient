# Data model: EV route & range planner

**Branch**: `003-route-planner` | **Date**: 2026-12-28

Phase 1 keeps everything in memory: the request, the provider-neutral route, the environment samples
and the plan. No table is added; phase 2 adds charge-point caching and phase 4 a coefficient row.

## Records (namespace `SharpToyotaClient.Dashboard.Services.Planning`)

### GeoPoint
| Field | Type | Notes |
|-------|------|-------|
| `Latitude` | `double` | WGS84, validated -90..90 |
| `Longitude` | `double` | WGS84, validated -180..180 |
| `ElevationM` | `double?` | from the router, `null` when unknown |

### RoutePath
| Field | Type | Notes |
|-------|------|-------|
| `Provider` | `string` | `brouter` / `openrouteservice` |
| `Profile` | `string` | provider profile used |
| `DistanceKm` | `double` | from the provider |
| `DurationMinutes` | `double` | provider duration (no traffic modelling) |
| `Geometry` | `IReadOnlyList<GeoPoint>` | downsampled to ≤ 500 points for the API |
| `Segments` | `IReadOnlyList<RouteSegment>` | the simulation units |

### RouteSegment
| Field | Type | Notes |
|-------|------|-------|
| `DistanceKm` | `double` | |
| `DurationMinutes` | `double` | derived from the provider's time |
| `SpeedKmh` | `double` | `distance / duration`, capped 5..160 |
| `SpeedLimitKmh` | `double?` | from `maxspeed` when present |
| `RoadClass` | `string?` | `highway=*` value when present |
| `ClimbM` / `DescentM` | `double` | absolute metres up/down in this segment |
| `BearingDeg` | `double` | initial bearing of the segment, 0 = north |
| `Start` | `GeoPoint` | first point of the segment |

### RouteWeatherSample
| Field | Type | Notes |
|-------|------|-------|
| `Point` | `GeoPoint` | rounded to two decimals before it is sent |
| `ByDistanceKm` | `double` | offset along the route |
| `EtaUtc` | `DateTimeOffset` | departure + cumulative duration |
| `TemperatureC` | `double?` | forecast at the whole hour of the ETA |
| `WindSpeedKmh` | `double?` | |
| `WindFromDeg` | `double?` | meteorological "from" direction |

### RoutePlanRequest (API body)
| Field | Type | Default | Validation |
|-------|------|---------|------------|
| `origin`, `destination` | `GeoPoint` object | required | not equal to each other |
| `waypoints` | array | `[]` | max 5 |
| `departureUtc` | ISO-8601 | now | not more than 16 days ahead for weather |
| `startSocPercent` | `double?` | vehicle's last snapshot | 0..100 |
| `reserveSocPercent` | `double?` | `PLANNING_RESERVE_SOC` (10) | 0..50 |
| `climateOn` | `bool?` | `false` | |
| `styleFactor` | `double?` | `1.0` | 0.8..1.3 |
| `massKg` | `double?` | `PLANNING_MASS_KG` (1950) | 1000..3500 |
| `provider` | `string?` | `PLANNING_PROVIDER` | known provider |

### RoutePlan (response)
| Field | Type | Notes |
|-------|------|-------|
| `vin`, `profile` | `string?` | |
| `provider`, `profileName` | `string` | provenance |
| `distanceKm`, `durationMinutes` | `double` | |
| `energyKwh`, `consumptionKwhPer100Km` | `double` | |
| `startSocPercent`, `arrivalSocPercent`, `reserveSocPercent` | `double` | |
| `feasible` | `bool` | `arrival >= reserve` |
| `quality` | `string` | `measured` / `mixed` / `estimated_from_reference` |
| `weather` | `string` | `forecast` / `unavailable` / `beyond_horizon` |
| `elevation` | `string` | `provider` / `unavailable` |
| `legs` | array | ~10 km buckets with SOC and weather |
| `warnings` | array | `{ code, message }` |
| `asOfUtc` | ISO-8601 | |

### PlanningOptions (config)
| Key | Default | Notes |
|-----|---------|-------|
| `PLANNING_PROVIDER` | `brouter` | `brouter`, `openrouteservice`, `off` |
| `PLANNING_BASE_URL` | empty | overrides the provider host (self-hosted BRouter) |
| `PLANNING_PROFILE` | `car-eco` | BRouter profile; ORS uses `driving-car` |
| `ROUTING_API_KEY` | empty | only for OpenRouteService |
| `PLANNING_RESERVE_SOC` | `10` | default arrival reserve |
| `PLANNING_MASS_KG` | `1950` | kerb weight used for elevation |
| `PLANNING_CDA` | `0.75` | drag area for the wind term |
| `PLANNING_AUX_KW` | `0.35` | 12 V + electronics |
| `PLANNING_CLIMATE_KW` | `1.0` | when climate is on |
| `PLANNING_CACHE_MINUTES` | `10` | route cache TTL |
