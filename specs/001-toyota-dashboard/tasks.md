# Tasks — 001-toyota-dashboard

**Input**: [plan.md](./plan.md) | [spec.md](./spec.md) | [data-model.md](./data-model.md)

Legend: `[ ]` todo, `[X]` done. Tasks are grouped so the solution builds and tests pass after each
phase.

## Phase A — Toolchain & library upgrade to .NET 11 / C# 15

- [X] **T001** Pin SDK 11.0.101 (`rollForward: latestFeature`) in `global.json`.
- [X] **T002** Add repository `Directory.Build.props` with `net11.0`, `LangVersion 15.0`, nullable,
      implicit usings, deterministic/source-link settings.
- [X] **T003** Retarget `src/SharpToyotaClient/SharpToyotaClient.csproj` to `net11.0`, bump version to
      2.0.0 and update `Microsoft.Extensions.*` to 11.0.1 / latest JWT package.
- [X] **T004** Retarget demo console app and `tests/SharpToyotaClient.Tests` to `net11.0`.
- [X] **T005** Build the library + existing tests, fix any C# 15 / .NET 11 fallout.
- [X] **T006** Update README/CHANGELOG badges and notes for .NET 11 / C# 15.

## Phase B — Dashboard skeleton (User Story 5 prerequisite)

- [X] **T007** Create `src/SharpToyotaClient.Dashboard` Blazor Web App (interactive server) and add it
      to `SharpToyotaClient.slnx`.
- [X] **T008** Remove template assets, wire `Program.cs` (SafeWebCore, SharpCoreDB, Toyota client,
      services, endpoints).
- [X] **T009** Implement `DashboardDatabase` (SharpCoreDB open, schema bootstrap, gate, health probe).
- [X] **T010** Implement records + repositories (`vehicles`, `vehicle_snapshots`, `trips`, `sync_runs`,
      `app_settings`).
- [X] **T011** Implement `SnapshotId` (ULID-style) and unit-value normalisation helpers.

## Phase C — Sync pipeline (User Story 1)

- [X] **T012** Implement `SnapshotMapper` (API models → `SnapshotRecord`, unit normalisation).
- [X] **T013** Implement `TripMapper` (trips payload → `TripRecord`, idempotent ids, derived speeds).
- [X] **T014** Implement `ToyotaSession` (login, one-shot re-auth retry, no credential logging).
- [X] **T015** Implement `VehicleSyncService` background worker (status + trips + retention + sync log).
- [X] **T016** Implement manual refresh path used by the UI and the API.

## Phase D — Home Assistant MQTT (User Story 3)

- [X] **T017** Add `MqttOptions`/`HomeAssistantOptions` and configuration binding.
- [X] **T018** Implement pure `HomeAssistantDiscovery` payload builder (sensors, binary sensors,
      device tracker, lock/switch/button).
- [X] **T019** Implement `MqttConnection` over MQTTnet 5 (connect, retained publish, subscribe, will,
      reconnect with backoff).
- [X] **T020** Implement `HomeAssistantPublisher` background worker (discovery on start, state after
      each sync, command handling, graceful offline).

## Phase E — UI (User Stories 1, 2, 4)

- [X] **T021** Design system: `app.css` (dark/light, cards, grids, responsive), layout + nav.
- [X] **T022** Home page: vehicle cards with battery/fuel gauge, ranges, odometer, lock/climate/doors,
      location link, freshness banner, refresh + command buttons with confirmation.
- [X] **T023** Trips page: date filter, paged table, totals, CSV download.
- [X] **T024** Statistics page: server-rendered SVG trend chart + weekly aggregates.
- [X] **T025** Settings page: read-only configuration overview, sync runs, environment hints, logout.
- [X] **T026** Login page + cookie auth middleware (only when `DASHBOARD_PASSWORD` is set).

## Phase F — Endpoints & security

- [X] **T027** `/healthz` endpoint.
- [X] **T028** JSON API endpoints (vehicles, latest, trips, CSV, refresh, commands) with error envelope.
- [X] **T029** SafeWebCore integration: `BlazorWebSocket` preset, `UseNetSecureHeaders`, diagnostics
      off in production, security headers verified on responses.

## Phase G — Tests

- [X] **T030** Create `tests/SharpToyotaClient.Dashboard.Tests` (xUnit v3, `net11.0`).
- [X] **T031** Tests: `SnapshotMapper`, `TripMapper`, unit normalisation, `SnapshotId`.
- [X] **T032** Tests: repositories against a temporary `.scdb` (insert/read/latest/upsert/retention).
- [X] **T033** Tests: `HomeAssistantDiscovery` topics/unique ids/sensor set and CSV exporter.
- [X] **T034** Run the full test suite offline.

## Phase H — Packaging & documentation

- [X] **T035** Multi-stage `Dockerfile` (non-root, health check, port 8080) + `.dockerignore`.
- [X] **T036** `docker-compose.yml` with `/data` volume and `.env` template.
- [X] **T037** `toyota_dashboard/` add-on + `repository.yaml` (config.yaml, README).
- [X] **T038** `docs/DASHBOARD.md`, `docs/HOME_ASSISTANT.md`, `docs/DOCKER.md`.
- [X] **T039** Update root `README.md`, `CHANGELOG.md`, `docs/ARCHITECTURE.md` for the dashboard.
- [X] **T040** Validate: `dotnet build` solution, `dotnet test`, `docker build`, container smoke test
      (`/healthz`, `/`, `/api/vehicles`) with an empty database.

## Dependencies

- Phase B depends on Phase A (same TFM).
- Phases C and D depend on B (database + options).
- Phase E depends on C (data) and D (status).
- Phase F depends on E (pages exist to link).
- Phase G can start once mappers/repositories exist; final run after H.
- Phase H depends on A–G.
