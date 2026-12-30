# Tasks: EV route & range planner

**Input**: design documents in `/specs/003-route-planner/`
**Prerequisites**: plan.md, spec.md, research.md, data-model.md, contracts/

**Tests**: the model and both parsers are covered by offline tests (project convention: calculations
are pure and tested, see `EvEnergy`).

## Phase 1: Setup

- [x] T001 Create `Services/Planning/` with `PlanningOptions` (provider, base URL, profile, key,
      reserve, mass, CdA, aux/climate power, cache TTL) and register it in `Program.cs`
- [x] T002 Add `PlanningOptions` env/add-on parsing with the `FirstNonEmpty`/`Parse*` helpers already
      used for the weather probe

## Phase 2: Foundational (blocks every story)

- [x] T003 `PlanningModels.cs`: `GeoPoint`, `RouteSegment`, `RoutePath`, `RouteWeatherSample`,
      `RoutePlanRequest`, `RouteLeg`, `RoutePlan`, `PlanWarning`, `RoutingException`
- [x] T004 `IRouteProvider` + `RoutingProviderRegistry` (resolve by key, report `IsConfigured`)
- [x] T005 `BRouterRouteProvider`: geojson parse by header name, message rows → segments, totals
      authoritative, downsampled geometry
- [x] T006 `OpenRouteServiceProvider`: POST geojson with `elevation: true`, geometry + summary
- [x] T007 `IRouteWeatherSource` + `OpenMeteoRouteWeather`: hourly temperature/wind for a list of
      rounded points, nearest hour per ETA, horizon guard
- [x] T008 `RouteEnergyModel`: speed curve from buckets (piecewise linear) with reference fallback,
      temperature multiplier, wind term, elevation with recuperation, climate/aux, style factor

## Phase 3: User Story 1 — "Haal ik het?" (P1) — MVP

- [x] T009 [US1] `RoutePlannerService`: route → weather samples → model → legs, SOC curve, quality
      label, warnings, infeasibility
- [x] T010 [US1] Route cache (TTL + max entries) keyed on provider/profile/coords/departure hour
- [x] T011 [US1] `POST /api/vehicles/{vin}/plan` with validation and error mapping
- [x] T012 [US1] `GET /api/planning/providers`
- [x] T013 [US1] Tests: speed curve, temperature curve, wind symmetric head/tail, climb/descent,
      climate per hour, reserve breach, BRouter + ORS parsers, cache hit
- [x] T014 [US1] Docs: `docs/DASHBOARD-API.md`, `docs/DASHBOARD.md`, `.env.example`, CHANGELOG

## Phase 4: User Story 2 — charging stops (P2)

- [x] T015 [US2] `IChargePointSource` + Open Charge Map and Overpass implementations
- [x] T016 [US2] Corridor filter (lateral distance), DC ≥ `PLANNING_MIN_DC_KW`, connector filter
- [x] T017 [US2] Charging time from the measured curve with profile power caps
- [x] T018 [US2] Stop selection: time-optimal dynamic programming with reserve constraints
- [ ] T019 [US2] Alternatives in the response (gap reporting is done; the top-3 alternatives are phase 2.1)
- [x] T020 [US2] Tests: single stop, two stops, unreachable gap, taper time, DC preference

## Phase 5: User Story 3 — planner page (P3)

- [x] T021 [US3] `/planner` page: form, map (existing `TileMap`), SOC chart, stop table, warnings
- [x] T022 [US3] `.po` entries for five languages + unit formatting
- [ ] T023 [US3] Remember the last plan per VIN (the page recalculates; the route cache keeps the provider quiet)
- [ ] T024 [US3] Optional Home Assistant sensor with arrival SOC for automations
- [x] T025 [US3] Page render test (screenshots follow with the UI pass)
- [ ] T025b [US3] Expose `planning_provider`, `planning_profile` and `planning_reserve_soc` as Home
      Assistant app options (`config.yaml`, `AddOnOptions`, `translations/*.yaml`); phase 1 is
      API-only, so the keyless BRouter default works but `PLANNING_PROVIDER=off` cannot be set there yet

## Phase 6: User Story 4 — self-calibration (P4)

- [x] T026 [US4] Historical weather backfill per trip (Open-Meteo historical API)
- [x] T027 [US4] Least-squares fit for CdA, Crr, style and temperature coefficient with guards
- [x] T028 [US4] Store the fitted coefficients in `app_settings`, versioned and resettable
- [x] T029 [US4] Hold-out evaluation and a Settings panel showing the fit quality

## Phase 5 — SharpCoreDB vector engine (dogfood)

- [x] T030 Trip feature vector (13 dimensions) from the car's own numbers, no embedding model
- [x] T031 `trip_vectors` table with a `VECTOR(13)` column and a schema-declared HNSW index
- [x] T032 Ranking through `ORDER BY vec_distance_cosine(…) LIMIT k`, vehicle filter applied in code
- [x] T033 `GET /api/vehicles/{vin}/trips/{tripId}/similar` and `POST /api/vehicles/{vin}/trips/vectors/refresh`
- [x] T034 Document the integration and the engine defects in `docs/SHARPCOREDB.md`; report them upstream
      (MPCoreDeveloper/SharpCoreDB#1056)
- [ ] T035 "Similar trips" panel on the Trips page (the API is ready; UI + i18n keys pending)
- [ ] T036 Hybrid search over trips (BM25 + vector RRF) with `SharpCoreDB.HybridSearch`

## Dependencies

- Phase 2 is a hard prerequisite for phases 3-6.
- US2 depends on US1 (SOC simulation) and on T007 for the weather along the route.
- US3 depends on US1 and optionally US2.
- US4 depends only on US1's model and the trip history.

## Implementation strategy

Phase 1 ships a useful answer with zero configuration and zero new dependencies; every later phase
adds information to the same model instead of replacing it. T013 is the gate: no phase 1 merge
without the offline tests green.
