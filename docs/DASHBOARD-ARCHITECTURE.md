# Dashboard architecture

How the Blazor dashboard, the Toyota client, SharpCoreDB and MQTT fit together. For behaviour and
calculations see [DASHBOARD.md](DASHBOARD.md); for the client library architecture see
[ARCHITECTURE.md](ARCHITECTURE.md).

## Component map

```text
Toyota Connected Services
        | HTTPS/JSON
        v
SharpToyotaClient  --->  ToyotaSession (credentials, token cache, retry)
        |
        v
SyncCoordinator  --->  VehicleRepository
        |              SnapshotRepository
        |              TripRepository
        |              SyncRunRepository
        |              SettingsRepository
        v
SharpCoreDB (single encrypted .scdb file)
        ^
        |  bounded queries behind one SemaphoreSlim
        |
+-------+---------------------------+
|                                   |
EvAnalyticsService                  Blazor Server UI
  EvEnergy (pure)                   Home / Energy / Trips / Stats / Settings
  EnergyRepository                  Cookie auth / unlock
  EvSettingsProvider                  |
        |                             v
        v                          SignalR (interactive server)
HomeAssistantPublisher
  MqttConnection (MQTTnet 5)
  Discovery + state + JSON dump
        |
        v
Mosquitto / Home Assistant
```

## Request pipeline

```text
Kestrel
  -> ForwardedHeaders
  -> SafeWebCore (nonce CSP, A+ headers)
  -> Authentication / Authorization (optional cookie)
  -> Antiforgery
  -> locked-database redirect (423 for /api)
  -> static assets
  -> /healthz, /api/*, /auth/*
  -> Blazor interactive server components
```

The UI never calls Toyota directly. It reads the database and reacts to `SyncCoordinator.CycleCompleted`.

## Background workers

| Worker | Responsibility |
|--------|----------------|
| `VehicleSyncService` | Timer; calls `SyncCoordinator.RunCycleAsync` every `SYNC_INTERVAL_MINUTES` |
| `HomeAssistantPublisher` | MQTT discovery/state, JSON dump, input topics, commands, availability |

A cycle is serialised by a semaphore, so a manual refresh never overlaps the timer. Toyota, MQTT and
analytics failures are logged and never delete stored data.

## Data model

Core tables:

| Table | Purpose |
|-------|---------|
| `vehicles` | VIN, nickname, model, EV/climate/lock capabilities, first/last seen |
| `vehicle_snapshots` | SOC, range, odometer, charging, climate, lock, doors/windows, location |
| `trips` | trip id, times, distance, duration, speeds, route JSON |
| `sync_runs` | audit of status/trip/command runs |
| `app_settings` | runtime settings (including EV parameters) |
| `app_secrets` | encrypted Toyota/MQTT secrets |

Derived EV tables (rebuildable):

| Table | Purpose |
|-------|---------|
| `energy_sessions` | detected charging sessions, measured/estimated loss, power, cost |
| `energy_session_overrides` | manual meter reading per session (survives recomputation) |
| `trip_energy` | kWh and kWh/100 km per trip, method `soc`/`estimate` |
| `meter_readings` | cumulative wallbox counters |
| `ambient_temperatures` | outdoor temperature samples for buckets |

Snapshots are immutable. Sessions and trip energy are derived data: they are replaced for the analysis
window on every analytics run. Manual meter overrides live separately, so recomputation cannot lose them.

## Why queries are bounded

SharpCoreDB's single-file layout stores `CREATE INDEX` in the catalogue but does not build a physical
index. A `WHERE vin = ? ORDER BY … LIMIT 1` is therefore a scan plus sort. Every repository method is
written accordingly:

- one indexed-looking predicate per vehicle;
- explicit `LIMIT`;
- date windows (30/90/365 days);
- daily aggregation in code;
- retention pruning;
- one bounded query per vehicle instead of a global `ORDER BY … LIMIT n`.

The measured numbers and consequences are documented in
[DASHBOARD.md](DASHBOARD.md#why-every-query-is-bounded).

## SharpCoreDB startup warmup

SharpCoreDB loads a table cache lazily on first read. When that first read happens inside Blazor's
`RendererSynchronizationContext`, the loader can block on its own continuation. `DashboardSchema.Apply`
therefore reads every table once at startup, outside any UI context. This is a correctness measure, not a
performance tweak. It was found by a container smoke test and is covered indirectly by the page-render
tests.

## EV analytics flow

1. `SnapshotRepository.GetEnergyHistoryAsync` loads battery-bearing snapshots for the analysis window
   (up to 120 days, 50k rows).
2. `EvEnergy.DetectSessions` builds charging sessions from status transitions, SOC deltas, gaps and
   peak intervals; it applies wallbox deltas and manual overrides.
3. `EnergyRepository.ReplaceSessionsAsync` replaces derived sessions.
4. `EvEnergy.EstimateTripEnergy` attributes energy to trips from SOC drops (or distance fallback).
5. `EvEnergy.BuildBudget` splits parked energy into climate and standby; sessions contribute loss.
6. `EvEnergy.ByTemperature`, `BySpeed`, `EstimateFullRangeTrend` and `BuildDaily` produce the breakdowns.
7. `EvEnergy.Summarise` aggregates the period; `EvAnalyticsService` caches the report for 45 seconds.
8. `HomeAssistantPublisher` publishes the same summary and a full JSON dump.

All calculations are pure functions in `EvEnergy`; no database or network access leaks into them.

## Threading and caching

- One `DashboardDatabase` instance and one `SemaphoreSlim` guard all SharpCoreDB access.
- `EvAnalyticsService` serialises report computation with its own semaphore and caches per
  `vin:period`.
- Cache invalidation: manual refresh, meter/ambient/price updates and EV settings save.
- MQTT uses a bounded channel for sync signals; dropping a signal is harmless because the next cycle
  republishes.

## MQTT design

- One discovery payload per entity under `homeassistant/<component>/toyota_<vin>/<object>/config`.
- Retained state topics under `toyota/<vin>/...`.
- `toyota/<vin>/state` is a retained full JSON dump.
- Input topics (`charger_energy`, `ambient_temperature`, `electricity_price`) are always subscribed.
- Command topics (lock, climate, refresh) only when `ENABLE_REMOTE_COMMANDS=true`.
- `ConnectionGeneration` increments on every connect; the publisher re-subscribes after a broker change.
- Availability is the broker Last-Will topic, so a crashed container marks entities unavailable.

## Security boundaries

- Toyota credentials: encrypted at rest, never logged, never returned by the API.
- MQTT inputs are numeric-only; invalid payloads are ignored and logged.
- Remote commands are opt-in and require a UI confirmation step.
- CSP allows only optional OSM tiles; `MAP_TILES=false` removes even that exception.
- The JSON dump contains location/energy; put MQTT on a trusted broker.

## Extension points

| Want to… | Touch |
|----------|-------|
| Support a new Toyota payload field | `Models/ResponseModels.cs`, `SnapshotMapper`, schema/repository |
| Add a new EV model profile | `Data/VehicleProfile.cs` (stable key, capacity, reference, AC/DC, phases) and the Settings picker |
| Change a calculation | `Services/EvEnergy.cs` + tests |
| Add an MQTT sensor | `HomeAssistantEntities.cs` + `HomeAssistantTests` |
| Add an HTTP endpoint | `Endpoints/ApiEndpoints.cs` + `DASHBOARD-API.md` |
| Change a page | `Components/Pages/*.razor` + `PageRenderTests` |

New derived data must be reconstructable from snapshots + inputs and covered by offline tests.

