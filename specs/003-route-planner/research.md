# Research: EV route & range planner

**Date**: 2026-12-28 | **Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

## R1 — Routing provider

**Decision**: BRouter as the keyless default (`https://brouter.de/brouter`, profile `car-eco`,
`format=geojson`), OpenRouteService as the optional keyed alternative
(`POST /v2/directions/{profile}/geojson`, `elevation: true`).

**Rationale**: BRouter returns everything the model needs in one response: per-way rows with
distance, elevation, `WayTags` (including `maxspeed` and `highway`) and cumulative time, plus the
geometry with altitude. It needs no key, so a fresh install can plan a route immediately, and it can
be self-hosted with `PLANNING_BASE_URL` for unlimited use. ORS adds a hosted service with a small
free daily quota and returns elevation too, so it is a good second option for people who already have
a key.

**Alternatives rejected**: OSRM demo — no elevation and no SLA, and its demo host explicitly asks for
light use; Valhalla — excellent data but a full EU import does not fit in a Home Assistant add-on;
GraphHopper — hosted API is paid, self-hosting is heavier than BRouter for the same information.

**Measured details** (from a live BRouter response, 6.75 km route): `properties.track-length` in
metres, `properties.total-time` in seconds, `properties["filtered ascend"]`/`plain-ascend` in metres,
`geometry.coordinates` as `[lon, lat, elevation]`, and `properties.messages` with a header row
`Longitude, Latitude, Elevation, Distance, CostPerKm, ElevCost, TurnCost, NodeCost, InitialCost,
WayTags, NodeTags, Time, Energy`. The sample rows confirm `Distance` is metres per way and `Time` is
cumulative seconds (22, 28, 38 …), longitude is scaled by 1e5 and latitude by 1e6. The parser reads
the header row instead of hard-coding indices, so a column order change degrades into a fallback
instead of silently misreading data.

## R2 — Weather and wind

**Decision**: Open-Meteo forecast API, hourly `temperature_2m`, `wind_speed_10m`,
`wind_direction_10m`, `wind_speed_unit=kmh`, `timezone=UTC`, multiple coordinates in one request.

**Rationale**: already used by the ambient probe, keyless for non-commercial use, supports a
comma-separated coordinate list (one call for all sample points), and it is the only source in the
current provider set that exposes wind for free. MET Norway would also work but needs one call per
point and its terms require a descriptive User-Agent.

**Modelling notes**: Open-Meteo reports the direction the wind comes **from**, so the headwind
component along a bearing is `speed * cos(direction - bearing)`. The forecast is a 10 m wind; at road
level the car sees roughly 60% of it, hence the 0.6 factor. Points are rounded to two decimals before
they leave the process, exactly like the ambient probe.

## R3 — Elevation

**Decision**: take elevation from the routing provider; treat "unknown" as unknown instead of
inventing zero.

**Rationale**: both providers ship altitude in the geometry. A separate elevation call
(Open-Meteo `/v1/elevation`, Copernicus DEM 90 m, max 100 points, keyless) stays as a documented
fallback for providers without it, but adding it to phase 1 would double the network calls for no
gain.

## R4 — Consumption model

**Decision**: empirical base + physical deltas. The base consumption per speed comes from the
vehicle's own buckets (piecewise linear on the bucket midpoints); wind and elevation are applied as
increments derived from physics, not as a second full model.

**Rationale**: a pure physics model (CdA, Crr, mass, drivetrain efficiency, HVAC map) needs five
unknowns that Toyota does not report and that vary per trip; a pure lookup model cannot answer "what
if there is headwind". Mixing the two at the *increment* level avoids double counting: the empirical
base already contains the average wind and elevation of the measured trips.

**Numbers used** (documented in the model): air density 1.225 kg/m³, CdA 0.75 m² (bZ4X class),
mass 1 950 kg, drivetrain efficiency 0.90, recuperation 0.55, auxiliary 0.35 kW, climate 1.0 kW when
on, and a reference curve normalised at 90 km/h `0.42 - 0.10x + 0.68x²`.

## R5 — Charge points (phase 2)

**Decision**: Open Charge Map as the primary source (free key, `Connections` with connector type and
`PowerKW`, `StatusType`), OSM Overpass (`amenity=charging_station`, `socket:ccs`, `maxpower`) as the
keyless fallback. Long-trip rule: DC only, `>= PLANNING_MIN_DC_KW` (default 50 kW), AC only for
destination charging.

**Rationale**: OCM is the only free source with connector and power metadata worldwide; Overpass
covers the Netherlands and Germany well and needs no registration. Neither has reliable live status,
so the plan must label availability as "reported by the community".

**Alternatives rejected**: TomTom/HERE EV routing — accurate and includes dynamic availability, but
paid and it would take over the routing, removing the "own consumption" model that is the point of
this feature. Chargeprice — paid, only needed for per-kWh prices (phase 2 optional).

## R6 — Charging time (phase 2)

**Decision**: use the vehicle's measured curve (`EvEnergy.BuildPowerCurve` output, already served by
`GET /charging/{sessionId}/curve`) as a tapering model from the current SOC, capped by the profile's
`MaxAcPowerKw`/`MaxDcPowerKw`. Without measured sessions, fall back to a documented default curve
(peak until 55%, linear taper to 10 kW at 85%).

**Rationale**: the dashboard already knows the real curve of this car; a planner that assumes a flat
50 kW would be wrong by 15-20 minutes per stop on a bZ4X.

## R7 — Caching and quotas

**Decision**: in-memory route cache keyed on provider + profile + rounded coordinates + departure
hour, TTL 10 minutes, at most 32 entries. Weather is fetched per plan (multiple coordinates in one
request) and not cached separately.

**Rationale**: BRouter's public server is fair-use and ORS has a daily quota; a user who tweaks the
start SOC would otherwise re-route the same trip ten times. Route data is deterministic for a day, so
a 10-minute TTL is conservative. No database table is needed in phase 1.

## R8 — Privacy

**Decision**: the planner runs only on an explicit request, sends the route coordinates to the
configured provider (that is inherent to routing) and rounded coordinates (2 decimals, ~1 km) to the
weather service. Both providers are named in the response. Nothing about the plan is published to
MQTT unless a later phase adds it explicitly.

**Rationale**: the ambient probe's existing rule ("the exact parking spot never leaves the host")
cannot hold for routing, so the trade-off is made visible instead of hidden: documentation names the
hosts, `PLANNING_PROVIDER=off` disables the feature, and `PLANNING_BASE_URL` allows a self-hosted
BRouter for users who want zero third-party traffic.

## R9 — Testing strategy

**Decision**: pure functions for the model and parsers, canned JSON fixtures for both providers, no
network in tests; the orchestration service is tested with fake providers.

**Rationale**: the repo already tests `EvEnergy` this way (254 tests, no network), which keeps the
suite fast and lets CI run without secrets.

## Open questions for phase 2/3

- Do we store the last plan per VIN (for the page reload) in `app_settings` or in memory only?
- Should a plan publish a Home Assistant sensor with the arrival SOC, or stay read-only?
- Which price source is acceptable for the "cheapest stop" option (paid API or manual €/kWh)?

