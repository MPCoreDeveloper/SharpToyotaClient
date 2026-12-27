# Feature Specification: .NET 11 Toyota Dashboard

**Feature Branch**: `001-toyota-dashboard`

**Created**: 2026-12-27

**Status**: Implemented (the status view has since become EV-first: fuel/ICE fields were removed from
the dashboard, API and MQTT in the energy-accounting release; see the changelog and docs/DASHBOARD.md).

**Input**: User description: "Upgrade SharpToyotaClient to C# 15 / .NET 11 and add a modern C# UI that runs in a Docker container, uses SharpCoreDB as its database, reuses as many MPCoreDeveloper modules as possible (SafeWebCore, etc.) and integrates with Home Assistant."

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Vehicle status at a glance (Priority: P1)

A Toyota owner opens the self-hosted dashboard and immediately sees the state of the car: battery/fuel level, electric and combustion range, odometer, charging state, climate state, lock state, open doors/windows and the last known location with a timestamp.

**Why this priority**: This is the core value. Without a reliable, readable status view the dashboard has no reason to exist.

**Independent Test**: Configure Toyota credentials, start the container, open `/`. The dashboard renders the latest snapshot from the database, and a manual refresh fetches fresh data from the MyToyota API.

**Acceptance Scenarios**:

1. **Given** valid credentials and an empty database, **When** the dashboard starts, **Then** it performs a first sync and renders a vehicle card with battery/fuel, range, odometer, lock, climate and location.
2. **Given** the dashboard is running, **When** the sync worker completes a cycle, **Then** the UI shows new values and the "last updated" timestamp without a page reload.
3. **Given** the Toyota API is unreachable, **When** the page is opened, **Then** the last known snapshot is still shown with a clear staleness warning instead of an error page.

---

### User Story 2 - History: trips and driving statistics (Priority: P2)

The owner opens the trips page, filters by date range, sees every trip with distance, duration, average speed and start/end coordinates, exports the list to CSV, and opens a statistics page with weekly totals and a range/level trend chart.

**Why this priority**: History turns a status viewer into a product; the reference project shows trips and statistics are the most used features after live status.

**Independent Test**: Sync trips, open `/trips`, apply a filter and export CSV; open `/statistics` and verify aggregates match the trips in the database.

**Acceptance Scenarios**:

1. **Given** trips exist, **When** the owner opens `/trips`, **Then** a newest-first list is shown with totals for distance and duration.
2. **Given** a date filter is applied, **When** the owner downloads the CSV, **Then** the CSV contains exactly the filtered trips with a header row.
3. **Given** at least two weeks of snapshots, **When** the owner opens `/statistics`, **Then** a chart shows range over time and totals per week.

---

### User Story 3 - Home Assistant integration (Priority: P2)

The owner points the dashboard at an MQTT broker. Home Assistant automatically discovers a device per vehicle with entities for battery, fuel, range, odometer, lock, climate, charging and location; states update after every sync cycle and the device becomes unavailable when the dashboard stops.

**Why this priority**: Home automation is the reason most users self-host this class of dashboard.

**Independent Test**: With a broker (e.g. Mosquitto), start the dashboard and confirm retained `homeassistant/<component>/<node>/<object>/config` messages plus state topics, and that `offline` is published on graceful shutdown.

**Acceptance Scenarios**:

1. **Given** MQTT configuration is present, **When** the dashboard starts, **Then** it publishes availability `online` and a discovery payload per entity with the vehicle as `device`.
2. **Given** a new snapshot is stored, **When** the cycle finishes, **Then** every state topic is updated with a retained message.
3. **Given** remote commands are enabled, **When** Home Assistant sends `lock`/`unlock` or `climate on/off` to the command topic, **Then** the dashboard calls the Toyota API and republishes the resulting state.

### User Story 4 - Remote control, opt-in (Priority: P3)

An owner who explicitly enables remote commands can start/stop climate control and lock/unlock the car from the dashboard, with an explicit confirmation step and a visible audit trail.

**Why this priority**: High value but risky (physical vehicle actions); it must never be on by default.

**Independent Test**: With `ENABLE_REMOTE_COMMANDS=true`, press "Start climate" and confirm the API call is logged and the snapshot refreshes; with the flag unset the button is disabled with an explanation.

**Acceptance Scenarios**:

1. **Given** remote commands are disabled, **When** a user opens the vehicle page, **Then** command buttons are disabled and a hint explains how to enable them.
2. **Given** remote commands are enabled, **When** the user confirms "unlock", **Then** the API call is made, the result is written to the sync log and the UI reflects the new state.
3. **Given** a remote command fails, **When** the API returns an error, **Then** the failure is shown to the user and no state is fabricated.

---

### User Story 5 - One-command deployment (Priority: P2)

An operator runs `docker compose up -d` on a Raspberry Pi or NAS, mounts `./data`, sets Toyota credentials through environment variables, and gets a working dashboard behind their own reverse proxy without installing a .NET SDK.

**Why this priority**: Self-hosting is the deployment model; needing a build toolchain on the host makes the product unusable.

**Independent Test**: Build the image, run it with a bind-mounted `/data`, confirm pages load, the database file is created in the volume and `/healthz` is healthy.

**Acceptance Scenarios**:

1. **Given** the published image and `docker-compose.yml`, **When** the container starts, **Then** the app listens on port 8080, writes `toyotaclient.scdb` under `/data` and passes its Docker health check.
2. **Given** the container is restarted, **When** it comes back up, **Then** existing snapshots and trips are still available.
3. **Given** no credentials are configured, **When** the dashboard starts, **Then** it stays healthy, shows a setup hint and never crashes.

---

### Edge Cases

- Toyota session expires mid-cycle: re-authenticate once, retry, then record a failed sync without losing stored data.
- Vehicle lacks a capability (no EV battery, no remote climate): hide or disable that section instead of showing `0` or errors.
- Snapshot values arrive as string, double or integer: mapping normalises them.
- MQTT broker down or credentials wrong: UI keeps working, publisher retries with backoff, sync worker is never blocked.
- Database password missing: fail fast at startup with an actionable message (encryption is never silently skipped).
- Two vehicles on one account: both appear, each with its own HA device and history.
- Thousands of snapshots: queries stay bounded (latest-per-vehicle, paged lists) and retention prunes old rows.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The client library MUST target `net11.0` with C# 15 and keep its public API source-compatible (no breaking change beyond the TFM/package major bump).
- **FR-002**: The dashboard MUST be an ASP.NET Core app using Blazor interactive server rendering, served from one container on port 8080.
- **FR-003**: The dashboard MUST persist vehicles, snapshots, trips, sync runs and settings in one encrypted SharpCoreDB file under the configured data directory.
- **FR-004**: The dashboard MUST run a background sync worker with a configurable interval (default 5 minutes) that stores one snapshot per vehicle per cycle and records every run.
- **FR-005**: The dashboard MUST sync trips for a configurable lookback (default 30 days) and upsert by trip identifier so re-syncs are idempotent.
- **FR-006**: Pages MUST render server-side without JavaScript build tooling and MUST show the last-updated timestamp and data age.
- **FR-007**: The app MUST apply SafeWebCore security headers using the Blazor/WebSocket preset so `securityheaders.com` reports A+ while SignalR works.
- **FR-008**: The app MUST publish Home Assistant MQTT discovery payloads (retained) per vehicle and update state topics after every successful sync.
- **FR-009**: The app MUST publish MQTT availability (`online` on start, `offline` through the broker will and on graceful shutdown).
- **FR-010**: Remote vehicle commands MUST stay disabled unless `ENABLE_REMOTE_COMMANDS` is explicitly true.
- **FR-011**: The app MUST expose `/healthz` (unauthenticated, minimal) and a JSON read API (`/api/vehicles`, `/api/vehicles/{vin}/latest`, `/api/vehicles/{vin}/trips`).
- **FR-012**: The app MUST support optional single-password authentication (cookie) enabled by `DASHBOARD_PASSWORD`; when unset it runs open on the trusted network and says so in the UI.
- **FR-013**: The app MUST never log Toyota credentials, tokens or the SharpCoreDB password.
- **FR-014**: The app MUST keep working (UI + stored data) when the Toyota API or MQTT broker is unavailable, surfacing the degradation in the UI.
- **FR-015**: The dashboard MUST offer CSV export of the filtered trip list.
- **FR-016**: The repo MUST provide a Dockerfile (multi-stage, .NET 11 SDK/ASP.NET images, non-root, health check) and `docker-compose.yml` with a `/data` volume.
- **FR-017**: The repo MUST ship a Home Assistant add-on definition that runs the same image.
- **FR-018**: Snapshot retention MUST be configurable (default 365 days) and pruned by the sync worker.
- **FR-019**: New logic (mapping, repositories, HA payloads, CSV) MUST be covered by unit tests that run offline.

### Key Entities

- **Vehicle**: car on the Toyota account — VIN (identity), nickname, model/description, capabilities (EV, climate, remote lock), last seen.
- **Snapshot**: point-in-time observation — battery level, fuel level, EV range, fuel range, odometer, charging status, remaining charge time, climate state, lock state, open doors/windows, latitude/longitude, location name, source, capture time.
- **Trip**: completed journey — trip id, start/end time, distance, duration, average/max speed, fuel consumed, start/end coordinates, route points.
- **SyncRun**: audit record — kind (status/trips/command), start/finish, outcome, message.
- **Setting**: runtime-adjustable key/value configuration.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A new operator reaches a rendered dashboard with live data in under 10 minutes from `docker compose up`, using only environment variables.
- **SC-002**: The status page responds in under 300 ms p95 with 10 000 stored snapshots.
- **SC-003**: Every accepted Toyota API response yields exactly one stored snapshot per vehicle per cycle (no duplicates), verified by tests.
- **SC-004**: Home Assistant discovers all supported entities without manual YAML.
- **SC-005**: `securityheaders.com` grades the deployment A or A+ with SignalR functional.
- **SC-006**: A container restart preserves 100% of stored snapshots and trips.

## Assumptions

- The user runs Home Assistant with an MQTT broker (Mosquitto add-on or external); no direct HA REST integration is required for v1.
- One Toyota account per deployment; multiple vehicles per account are supported.
- The MyToyota (Europe) endpoints and the public OneApp client key remain valid; the client already handles the 2026 endpoint migration.
- Linux containers (amd64/arm64) are the deployment target; Windows containers are out of scope.
- Maps are linked out to OpenStreetMap instead of embedded tiles, keeping CSP strict and the container key-free.
- Time is stored in UTC and rendered in the server's local timezone.


