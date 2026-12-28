# Implementation Plan: EV route & range planner

**Branch**: `003-route-planner` | **Date**: 2026-12-28 | **Spec**: [spec.md](./spec.md)

## Summary

Turn the measured trip efficiency into a forward-looking range model. A provider-neutral route is
fetched with an elevation profile (BRouter by default, OpenRouteService with a key), the forecast
temperature and wind are sampled along it at the estimated passing time (Open-Meteo hourly), and a
pure calculation walks the route segment by segment: speed-based base consumption from the vehicle's
own buckets, temperature multiplier, headwind/tailwind on the aerodynamic share, potential energy for
climbing with partial recuperation, plus climate and auxiliary power per hour. The result is an
energy figure, a per-leg SOC curve, warnings and a quality label. Charging stops (US2), the UI (US3)
and self-calibration (US4) build on the same model.

## Technical Context

**Language/Version**: C# 15 / .NET 11 (dashboard target `net11.0`)

**Primary Dependencies**: `HttpClient` + `System.Text.Json` only — no new NuGet packages

**Storage**: none for phase 1 (results stay in memory, routes cached in-process); phase 2 adds cached
charge points, phase 4 a fitted-coefficient row in `app_settings`

**Testing**: xUnit v3, canned provider payloads, no network

**Target Platform**: the existing Linux container (amd64/arm64) and the Home Assistant app

**Performance Goals**: cached plan < 3 s, cold plan < 8 s; provider calls at most 1 route + 1 weather
request per unique plan

**Constraints**: keyless out of the box, degrade on provider failure, two-decimal coordinates in
weather queries, no blocking of the sync loop

**Scale/Scope**: one plan per request, up to 5 waypoints and ~1 200 km of simulation

## Constitution Check

| Gate | Status | Notes |
|------|--------|-------|
| Reuse MPCoreDeveloper modules | PASS | SharpCoreDB untouched; no new dependencies |
| Security by default | PASS | API key from env/secret store, never logged; routes go only to the configured provider |
| Testable without network | PASS | Model + parsers are pure functions with canned JSON |
| No breaking changes | PASS | New endpoint and options only; existing `/api` shape unchanged |
| Privacy | PASS | On-demand only, rounded coordinates for weather, provider documented per plan |

## Design

```
POST /api/vehicles/{vin}/plan
        │
        ▼
RoutePlannerService ──► IRouteProvider ──► BRouter (keyless) / OpenRouteService (key)
        │                    └─► RoutePath { geometry, segments(maxspeed, climb), totals }
        ├──► IRouteWeatherSource ──► Open-Meteo hourly (temp, wind speed + direction)
        │                             sampled at ~8 points, ETA per point
        ├──► EvAnalyticsService.BuildReportAsync ──► EfficiencyBucket[] (speed, temperature)
        ├──► EvSettingsProvider ──► EvParameters (capacity, reference, AC/DC)
        ▼
RouteEnergyModel (pure) ──► RoutePlan { legs, soc curve, warnings, quality }
        │
        └──► in-memory route cache (TTL) per provider+coords+profile
```

**Energy per segment** (`RouteEnergyModel`):

```
B(v)        = own speed buckets (piecewise linear on bucket midpoints)
              else reference * (0.42 - 0.10*x + 0.68*x^2), x = v/90 km/h
m_temp      = own temperature buckets normalised at 20 °C, else 1 + 0.025*(20-T) clamped
F_emp       = B(v) * 36 N                     (kWh/100 km -> J/m)
F_aero      = 0.5 * 1.225 * CdA * v^2
share       = clamp(F_aero / F_emp, 0.15, 0.75)
m_wind      = 1 + share * (((v + 0.6*v_head)^2 / v^2) - 1)      clamp 0.6 .. 1.6
E_seg       = B(v)/100 * d * m_temp * m_wind * style
            + max(0, climb) * m*g/eta        (default eta 0.90)
            - min(descent, climb_so_far) * m*g*recuperation   (default 0.55)
            + (P_climate * climateOn + P_aux) * t
```

`v_head` is the wind component along the bearing (`wind_speed * cos(wind_from - bearing)`) and 0.6
accounts for the fact that the forecast is a 10 m wind, not the wind at road level.

## Files

```text
src/SharpToyotaClient.Dashboard/
├── Services/Planning/PlanningModels.cs        # GeoPoint, RouteSegment, RoutePath, RoutePlan...
├── Services/Planning/PlanningOptions.cs       # provider, base URL, profile, key, defaults
├── Services/Planning/IRouteProvider.cs        # provider contract + registry
├── Services/Planning/BRouterRouteProvider.cs  # geojson messages -> segments (default)
├── Services/Planning/OpenRouteServiceProvider.cs
├── Services/Planning/IRouteWeatherSource.cs   # + OpenMeteoRouteWeather
├── Services/Planning/RouteEnergyModel.cs      # the pure calculation above
├── Services/Planning/RoutePlannerService.cs   # orchestration, cache, quality label, warnings
├── Endpoints/ApiEndpoints.cs                  # POST /vehicles/{vin}/plan, GET /planning/providers
└── Program.cs                                 # options, DI, env parsing
tests/SharpToyotaClient.Dashboard.Tests/
├── RouteEnergyModelTests.cs                   # speed/temperature/wind/elevation/SOC
├── RouteProviderTests.cs                      # BRouter + ORS parsers, canned payloads
└── RoutePlannerApiTests.cs                    # contract, validation, cache (phase 1)
```

## Phase Overview

| Phase | Scope | Status |
|-------|-------|--------|
| 1 | US1: route + weather + own buckets + SOC curve, JSON API | implemented |
| 2 | US2: charge points (OCM/Overpass), DC selection, charging time from the measured curve | planned |
| 3 | US3: `/planner` page, i18n, map + SOC chart, HA sensor | planned |
| 4 | US4: fitted CdA/Crr/style/temperature from trip history | planned |
