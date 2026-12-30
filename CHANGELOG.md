# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- **Toyota account onboarding page (`/toyota-login`)**. Fresh installations without Toyota
  credentials are redirected straight to the login page instead of showing an empty dashboard.
  Saving the account immediately runs the first sync with a visible progress spinner; the page
  also announces progress and errors to assistive technology.

### Fixed

- Dutch sync summaries now use correct pluralization (`1 reis`, `2 reizen`, `1 momentopname`,
  `2 momentopnamen`) instead of `reis(en)`/`momentopname(n)`.

### Changed

- **SharpCoreDB upgraded to 2.3.22** (`SharpCoreDB` + `SharpCoreDB.VectorSearch`). The vector workarounds
  from 2.3.21 are gone: the HNSW index is declared in the schema with `CREATE VECTOR INDEX IF NOT EXISTS`
  (the declared `VECTOR(13)` dimension is used even on an empty table), writes keep the live index in
  step, `vec_distance_cosine` is projected in the `SELECT` list so the similarity score comes directly
  from SQL, and every opened database gets a scoped vector optimizer. `trip_vectors` upserts use
  `INSERT OR REPLACE` because 2.3.22 rejects `ON CONFLICT DO UPDATE` on a `VECTOR` column.

## [1.8.1] - 2026-12-29

### Fixed

- **Standalone HTTP Docker deployments** now work out of the box: HSTS, CSP
  `upgrade-insecure-requests` and the `Secure` flag on UI preference cookies are only enabled when
  the request uses HTTPS (directly or through `X-Forwarded-Proto`), while HTTPS deployments keep
  the full hardening.
- **Forwarded headers in containers** are now trusted from loopback and private networks, so Home
  Assistant ingress and reverse proxies that terminate TLS keep HTTPS detection.
- **`blazor.web.js` is included again in published images** (`RequiresAspNetWebAssets` is set
  explicitly for the Docker restore-before-copy build); interactive Blazor controls such as Save
  no longer fail with a 404.

## [1.8.0] - 2026-12-28

### Added

- **Similar trips on the SharpCoreDB vector engine** (spec 003, phase 5) — past trips can be ranked by
  resemblance instead of by route averages:
  - a new `trip_vectors` table with a `VECTOR(13)` column, filled from numbers the car already reports
    (distance, duration, average and maximum speed, consumption, SOC drop, hour of day, weekday, start
    position, driving bearing): no embedding model, no external service, nothing leaves the house;
  - an **HNSW vector index** (`CREATE VECTOR INDEX … USING HNSW`) and `ORDER BY vec_distance_cosine(…)`
    ranking, with the index built lazily once the first vectors exist;
  - `POST /api/vehicles/{vin}/trips/vectors/refresh` (rebuild) and
    `GET /api/vehicles/{vin}/trips/{tripId}/similar?limit=5` (nearest trips with a 0–1 similarity);
  - `AddVectorSupport()` from `SharpCoreDB.VectorSearch` 2.3.21 is registered in the app and in the
    test container, which is what makes `VECTOR(n)` and the `vec_distance_*` functions available.
- **`docs/SHARPCOREDB.md`** — why this dashboard is the SharpCoreDB reference application: the
  encryption story, the vector engine with the exact SQL, the feature-vector table, and the two engine
  defects we reproduced and reported upstream
  ([SharpCoreDB#1056](https://github.com/MPCoreDeveloper/SharpCoreDB/issues/1056)).

### Fixed

- The master-key unlock path no longer reports a raw engine exception when the password does not match
  the file; it returns to the unlock page with the *wrong password* message.

## [1.7.0] - 2026-12-28

### Added

- **Self-calibrating route model** (spec 003, phase 4) — the planner can now learn this car's physics
  from its own trips instead of using the profile reference:
  - the weather of older trips is backfilled from the Open-Meteo **historical forecast API** (one
    request per trip, stored in the new `trip_weather` table, capped per run and never fetched twice);
  - a **non-negative least-squares fit** (active-set Cholesky, column-scaled) solves
    `E/km = Crr·m·g/3600/η + ½ρ·CdA·v_rel²/3600/η + (P_aux + P_heat·max(0,20−T))/v` on the stored
    trips, with every fifth trip held out as an honest out-of-sample check;
  - coefficients outside the physical range (Crr, CdA, auxiliary and heating power) are refused
    instead of stored, and the model is versioned JSON in `app_settings`
    (`route.model.<VIN>`, `v1`) with a reset;
  - plans that use it are labelled `calibrated` and skip the bucket warnings; `PLANNING_USE_CALIBRATION`
    turns it off and the planner falls back to the measured buckets;
  - new `GET /api/vehicles/{vin}/calibration` (model + readiness), `POST …/calibration/fit` and
    `POST …/calibration/reset`, plus a **Route model** card in Settings that shows the fitted Crr, CdA,
    auxiliary power, heating power and hold-out error, and can fit or remove the model.
- **Tests** — 11 new ones: the fit recovers the coefficients of synthetic trips, too little data and
  implausible coefficients are refused, the model round-trips through JSON, consumption grows with
  speed/headwind/cold, the historical response picks the hour closest to departure, and the planner
  prefers the calibrated model over the buckets.

## [1.6.0] - 2026-12-28

### Added

- **Route and range planner** (spec 003, phases 1-3) — a new **Planner** page and
  `POST /api/vehicles/{vin}/plan` answer "does this car make the trip, and under which conditions?"
  for an origin, a destination and up to five waypoints:
  - the route comes from **BRouter** (keyless default, with elevation and per-way speed limits) or
    **OpenRouteService** (`ROUTING_API_KEY`); routes are cached in memory for `PLANNING_CACHE_MINUTES`;
  - **Open-Meteo** supplies the forecast temperature and wind at the estimated passing time of about
    eight points along the route, so headwind and cold are part of the answer;
  - the energy model uses the vehicle's **own measured speed and temperature buckets** as the
    empirical base and applies wind, elevation (with partial recuperation), climate and auxiliary
    power as increments, then walks the state of charge per leg and labels the quality
    (`measured` / `mixed` / `estimated_from_reference`);
  - when the trip does not fit, **DC charging stops** are planned from OpenStreetMap/Overpass
    (keyless) and optionally Open Charge Map (`OPENCHARGEMAP_API_KEY`), within
    `PLANNING_CORRIDOR_KM` of the route and at or above `PLANNING_MIN_DC_KW`; the time per stop comes
    from the vehicle's **own measured charging curve**, so the taper is included;
  - the page shows the verdict, the SOC curve with the reserve line, the per-leg table with headwind,
    the charging table, warnings and the route on the existing OSM map, in all five UI languages;
  - `GET /api/planning/providers` reports which provider is usable; nothing is persisted and no
    background polling is added.
- **Tests** — 56 planner tests in total (model math, both routing parsers, both charging-station
  parsers, the charging curve, the stop planner, request validation, an end-to-end service run on a
  700 km route with fake providers and a page render test). No test needs the network.

### Changed

- `RoutePlan` carries `geometry` (downsampled), `stops`, `chargingMinutes` and `totalMinutes`; the
  bare `arrivalSocPercent` now reflects the stops.

## [1.5.0] - 2026-12-28

### Added

- **Outside temperature in Home Assistant** — the weather providers and the
  `<base>/<vin>/input/ambient_temperature` topic now surface as a `temperature` sensor per vehicle
  (`toyota/<vin>/sensor/ambient_temperature`, `°C`, `measurement`), built from the newest stored
  reading. An inbound MQTT input triggers a republish within ~15 seconds instead of waiting for the
  next sync cycle. The retained JSON dump on `toyota/<vin>/state` carries the same value as
  `ambientTemperatureC` together with `ambientTemperatureUtc`, so templates can see how fresh the
  reading is; both fields are omitted while no reading exists. Reading the newest row is one indexed
  `WHERE vin = ? ORDER BY reported_utc DESC LIMIT 1` query (`ix_ambient_vin_time`).
- **Automatic outside temperature (Open-Meteo, Bright Sky, MET Norway, OpenWeatherMap)** — the
  Settings screen now offers a provider picker instead of a single hard-wired service. Open-Meteo is
  the default; it, Bright Sky (DWD) and MET Norway need no API key, while OpenWeatherMap works with a
  free key that is stored in the encrypted secret store and can be removed again from the same panel.
  The probe reads the air temperature at the car's last position rounded to two decimals, or at a
  fixed latitude/longitude, only for EVs, at most once per configured cache window per vehicle, and
  only when no ambient reading exists inside that window — so an MQTT or API reading stays
  authoritative. The configuration is re-read on every tick, so switching providers needs no restart;
  provider failures are logged and retried and never block a sync.
- **KNMI as a fifth provider, with per-provider API keys** — the Dutch 10-minute station network is
  available through the KNMI Data Platform EDR API (`knmi`). It needs a free API key, which travels
  as the raw `Authorization` header KNMI documents. Keys are now stored per provider
  (`weather.apikey.<provider>`), so KNMI and OpenWeatherMap can both be configured and switched
  without re-entering anything; a rejected key and an out-of-coverage position produce explicit
  messages instead of a bare status code.
- **NuGet publishing with Trusted Publishing (OIDC)** — `.github/workflows/publish-nuget.yml` packs
  `SharpToyotaClient` and publishes it with a short-lived key obtained by `NuGet/login@v1`, so no
  `NUGET_API_KEY` secret exists. The job is idempotent (skips versions that are already on
  nuget.org) and uploads the `.nupkg`/`.snupkg` as workflow artifacts.
- **Full preset documentation** — all 16 bZ4X/C-HR+ profiles are now tabulated in the README, the
  Home Assistant app README and the manuals — including the clarification that 64 kWh is *usable*
  (71.4 kWh gross) and that Toyota offers 1-phase 6.6 kW or 3-phase 11/22 kW, never 2-phase.

### Fixed

- **`dotnet pack` of the multi-targeted library (NU5026)** — `Directory.Build.props` set a
  `TargetFramework` fallback before the project body was evaluated. The outer build then collapsed to
  `net11.0` while `pack` still expected the `net10.0` output. The fallback is gone; every project
  declares its own TFM, and packing builds both assets again.

### Fixed

- **Toyota gateway headers are now enforced by tests (issue #1)** — `MyToyotaClient.CreateRequest`
  is `internal` and covered by `GatewayHeaderTests`, which assert that `x-osname`, `x-appversion`,
  `x-region`, `x-user-region`, `x-channel`, `x-brand`, `x-correlationid`, `datetime`, `x-api-key`,
  `API_KEY` and `user-agent` are always present. A missing header is only answered with a generic
  `403 Forbidden`, which made the 2026-12-16 Toyota change hard to diagnose.

### Changed

- **The client library now multi-targets `net10.0` and `net11.0`** so .NET 10 consumers (for
  example WPF apps on the LTS runtime) can use the fixed headers without upgrading to .NET 11.
  The dashboard app still resolves the `net11.0` asset.

## [1.4.0] - 2026-12-27

### Added

- **Home Assistant app** — the repository is a ready-to-add app repository with ingress, a `/healthz`
  watchdog, `backup: cold`, MQTT service discovery and English/Dutch option translations. The Blazor
  UI now honours `X-Forwarded-Prefix` and the legacy `X-Ingress-Path`, so links, redirects and SignalR
  work below `/api/hassio_ingress/<token>/`. A dedicated `sharp-toyota-dashboard-addon` image repairs
  the Supervisor's bind-mounted `/data` and then drops to the non-root `app` user.
- **EV-first dashboard** — fuel/ICE fields are gone from the overview, JSON API, CSV and Home
  Assistant discovery. The dashboard now tracks state of charge, charging and energy only.
- **Energy page (`/energy`)** — kWh accounting derived from SOC: consumption in kWh/100 km,
  charging sessions, measured or estimated charging loss, session/per-100-km cost, an energy budget
  (driving / climate / standby / charging loss), daily bars, efficiency by ambient temperature and
  average speed, and an estimated full-range battery-health trend.
- **EV energy engine** — `EvEnergy` detects charging sessions from snapshots, attributes trip energy
  from the SOC drop (with a distance-based fallback), splits parked energy into climate and standby
  drain, and labels every method. Derived rows live in `energy_sessions`, `trip_energy`,
  `meter_readings`, `ambient_temperatures` and `energy_session_overrides`.
- **Measured charging loss** — publish a cumulative wallbox counter on
  `toyota/<vin>/input/charger_energy`, enter a reading per session in the UI, or POST it to
  `/api/vehicles/{vin}/charging/{sessionId}/meter`. Without a counter the loss uses the configured
  AC/DC efficiency and is shown as *estimated*.
- **MQTT data freedom** — retained full JSON dump on `toyota/<vin>/state` plus input topics for
  charger energy, ambient temperature and electricity price; new EV discovery sensors (consumption,
  charging loss, cost, energy charged/driven/standby/climate, last charge, estimated full range).
- **EV settings** — usable battery capacity per vehicle, electricity price and AC/DC efficiency in
  Settings, environment (`EV_BATTERY_CAPACITY_KWH`, `ELECTRICITY_PRICE_PER_KWH`, `EV_AC_EFFICIENCY`,
  `EV_DC_EFFICIENCY`, `ENERGY_LOOKBACK_DAYS`) and add-on options.
- **Toyota EV profile presets** — per-vehicle picker in Settings (`energy.profile.<VIN>`) for the bZ4X
  2022–2024 with 1-phase 6.6 kW or 3-phase 11 kW (including the 20-inch/glass-roof Launch Edition at
  19.4 kWh/100 km), the 2025+ 57.7/73.1 kWh batteries with 11 or 22 kW AC, the bZ4X Touring 74.7 kWh,
  and the C-HR+ 57.7/77 kWh in FWD and AWD form. The API now also exposes gross capacity and AC phases.
- **bZ4X profile** — known model defaults (64 kWh usable / 71.4 kWh gross, 18.3 kWh/100 km, 11/150 kW),
  overridable per vehicle; reference-consumption comparison on the Energy page.
- **Charging curve per session** — power against SOC derived from snapshots
  (`GET …/charging/{sessionId}/curve`), exposing the bZ4X DC taper; AC/DC loss and peak-power split,
  plus a live estimate of the remaining time to 80% and 100% at the current average power.
- **EV metrics on the overview** — 30-day consumption, energy charged, charging loss and cost per
  vehicle on the home page, plus a monthly kWh/cost/loss table on the Energy page.
- **Published container** — multi-arch (`linux/amd64`, `linux/arm64`) image on GHCR
  (`ghcr.io/mpcoredeveloper/sharp-toyota-dashboard`) with `latest`, version and `sha-<commit>` tags,
  built and pushed by `.github/workflows/container.yml`.

### Documentation

- Complete repository documentation: docs index, configuration reference, dashboard API, dashboard
  architecture, troubleshooting and development guide.
- Dutch and English end-user manuals (`docs/MANUAL.md`, `docs/MANUAL-EN.md`) and generated
  **33-page PDFs** with cover, table of contents with page numbers, bZ4X/C-HR+ profiles, a UI/themes/
  languages chapter, worked energy calculations, HA automations and appendices.
- `scripts/build-manual.py` / `scripts/build-manual.ps1` reproduce both PDFs from Markdown using
  Python-Markdown, headless Chrome/Edge and pypdf/fpdf2 page-number stamping (`--language en`).
- Offline tests for session detection, measured vs estimated loss, trip energy, the energy budget,
  temperature/speed buckets, the summary, the energy repository and the Energy page render.

### Changed

- Trip payloads and CSV now expose `energy_kwh` / `kwh_per_100km` instead of `fuel_consumed_l`;
  recurring-route consumption is kWh/100 km.

### UI, accessibility and localization

- New responsive cockpit shell: a sticky desktop sidebar, mobile off-canvas drawer, Bootstrap-style
  cards/metrics/tables/buttons, a consistent page header and theme-aware controls. All pages keep
  working inside the Home Assistant ingress prefix.
- Theme picker with **System**, **Dark**, **Light** and **High contrast** modes. The choice is stored
  in `dashboard.theme`, rendered server-side to avoid a flash, and high contrast uses black/white/
  yellow tokens with 2 px borders and strong focus rings. Focus-visible styling and reduced-motion
  support are applied globally.
- Localization via embedded **Portable Object (`.po`)** catalogs in
  `src/SharpToyotaClient.Dashboard/Localization/Resources`: English (default/fallback), Dutch,
  German, French and Spanish. `RequestLocalization` selects the browser `Accept-Language` culture;
  the language picker writes the standard `.AspNetCore.Culture` cookie and overrides the browser on
  later visits. The selected culture drives dates, numbers and `<html lang>`.
- Secondary text is localized too: endpoint descriptions, sync-run kinds/outcomes/messages, sync
  diagnostics, meter/source labels, profile specs, reconnect modal, error banner, and localized
  duration/relative-age formatting. Unknown provider errors stay verbatim for support.
- Added `LocalizationTests` for catalog loading, culture normalization, fallback, duration/age
  formatting and sync-message mapping, and updated the page-render tests for the localized UI.
- Added an English UI client gallery to the README with live-vehicle dark, light and high-contrast
  screenshots (`docs/screenshots/`); VIN and location links are redacted in the published images.

### Fixed

- Preference cookies now always carry the `Secure` flag, and the catalog parser no longer contains
  unreachable null checks, clearing the SonarCloud quality gate.

## [1.3.1] - 2026-12-27

### Fixed

- Keep the per-trip “Map” links inside the Home Assistant ingress prefix.

## [2.2.0] - 2026-12-27

### Added

- **Trip route map** - the Trips page draws the stored GPS track of a trip as an inline SVG (start and
  end markers plus the route's own length) instead of only linking out to OpenStreetMap. The projection
  lives in `RouteGeometry` and runs locally: no tiles, no API key, no coordinates leaving the container.
- **Compare recurring routes** - `TripInsights.FindRecurringRoutes` groups trips whose start and end
  points are within 500 m of an earlier trip. The Statistics page lists each recurring route with its
  trip count, average distance, duration, speed, fuel consumption and the date it was last driven.
- **Service reminder** - the Statistics page estimates the next service from the odometer trend and a
  configurable interval (`SERVICE_INTERVAL_KM`, default 15 000 km): current odometer, next interval,
  remaining kilometres and an estimated date based on the observed distance per day.
- **Trip map with OpenStreetMap tiles** - opening "Map" on a trip now draws the stored GPS track over
  real OSM raster tiles (Web-Mercator, zoom chosen to fit the canvas, `crossorigin="anonymous"` so the
  dashboard's `COEP: require-corp` keeps working), with start/end markers and the required attribution.
  Tiles are the only third-party request: `MAP_TILES=false` removes the CSP `img-src` exception and
  falls back to the tile-less SVG track.
- 17 new offline tests: route parsing/projection, recurring-route grouping, the service estimate and
  server-side render tests for the Trips and Statistics pages (`HtmlRenderer`).

### Fixed

- **Toyota gateway headers** — requests now send `x-osname`, `x-user-region` and a `datetime`
  timestamp, and the client announces app version **2.26.1** (also the `x-client-ref` HMAC key).
  Toyota's gateway returned `403 {"detailedDescription": "Missing required field: x-osname"}` after its
  2026-12-16 change and refuses retired versions such as 2.14.0.
- **Migrated EV endpoints** — electric status moved to `/v1/vehicle/electric/status` and the realtime
  wake to `/v2/remote/electric/realtime-status`.
- **Trip GPS tracks** — the list endpoint stopped returning `route` on 2026-09-30, so
  `GetTripsAsync(Route = true)` fills each trip from `GET /v1/trips/{trip_id}`
  (`GetTripDetailAsync`); the dashboard upsert keeps an already stored track when a later sync has none.
- **Trip units** — Toyota reports `summary.length` in metres and `duration` in seconds; the mapper
  treated them as km/minutes, so a 12.6 km trip showed 12 610 km. Verified live on a bZ4X
  (length 9412, duration 703, averageSpeed 48.2 → 9.4 km in 11.7 min).
- **Range and odometer were lost** — `RangeValue.value` deserialises to a `JsonElement`, which
  `Units.ToDouble` did not handle, so EV range (287.7 km) and odometer (30 975 km) were stored as null
  until the JSON-element branch was added.
- **Snapshot ordering** — `captured_utc` is Toyota's last-update time and repeats while the car is
  parked; `GetLatestAsync`, history and the daily trend now use `stored_utc` as a tiebreaker so the
  newest sync is displayed.
- **Inline styles were blocked by the CSP** — the battery gauge (`style="--value:…"`) and the progress
  bars (`style="width:…"`) never rendered their values because `style-src` has no `'unsafe-inline'`.
  The gauge is now an SVG ring (`stroke-dasharray` + `pathLength`) and the bars are `<progress>`
  elements; the remaining inline margins became utility classes, so the console is free of CSP
  violations.
- **Vehicle capabilities and name** — the bZ4X reports `remoteServiceCapabilities` all false and
  advertises climate/lock in `extendedCapabilities`; both blocks are honoured now. A nickname that
  equals the VIN (Toyota's default) falls back to the model description.

### Changed

- The overview and trips pages hide fuel metrics for electric vehicles: a bZ4X otherwise showed
  "Fuel range —", "Fuel level —" and "Fuel used 0 L" next to its real battery data.
- Documented why every SharpCoreDB query here is bounded: on the single-file `.scdb` layout
  `CREATE INDEX` is persisted but no physical index is built (SharpCoreDB
  `docs/storage/SINGLE_FILE_SQL_LIMITATIONS.md`), measured at ~150-225 ms for a 1-row
  `WHERE vin … ORDER BY captured_utc DESC LIMIT 1` over 30 000 snapshots. The schema comment in
  `DashboardSchema` and `docs/DASHBOARD.md` now record this so the indexes are not mistaken for a
  performance guarantee.

## [2.1.0] - 2026-12-27

### Added

- **Credentials in the UI** — the Toyota account (e-mail + password) and the Home Assistant MQTT settings
  can be entered on the Settings page and are stored in the encrypted SharpCoreDB (`app_secrets`).
  Password values get an extra AES-256-GCM layer (PBKDF2-SHA256, 210 000 iterations, per-install salt),
  so a row copied out of a running instance is still ciphertext. Passwords are write-only: never rendered,
  never returned by the API, never logged.
- **Master-password resolution** — `SHARPCOREDB_PASSWORD` → add-on option `database_password` →
  `<data>/master.key` (0600, generated on first start or remembered after an unlock) → `/unlock` prompt
  when the database already exists. `/healthz` reports `locked` (still HTTP 200) and the key origin;
  a wrong password never truncates or rewrites the database.
- **Unlock page** (`/unlock`, `POST /auth/unlock`) with an optional “remember on this device”; while
  locked, everything except `/unlock`, `/healthz`, `/auth/*` and static assets redirects to `/unlock`
  and `/api/*` answers `423 Locked`.
- **Live credential changes** — `ToyotaSession` rebuilds its client when the credential fingerprint
  changes and `MqttConnection` drops/recreates the broker connection when MQTT settings change, so no
  restart is required. The MQTT publisher now starts disabled and enables itself once a broker is saved.
- **Development credential source** — `TOYOTA_CREDENTIALS_DIR` reads `ToyotaClientUsername.txt` /
  `ToyotaClientPassword.txt` (e.g. `C:\Credentials`) outside Production.
- **Credential precedence**: dashboard (DB) → environment → configuration/add-on → development folder.
- 15 new offline tests (secret protection, master-key resolution, locked-mode behaviour, credential
  precedence, secret repository) and `CodePage=65001` in `Directory.Build.props` so UTF-8 sources render
  correctly on every machine.

### Changed

- The dashboard no longer refuses to start without `SHARPCOREDB_PASSWORD`; it generates a key file or
  starts locked instead.
- `SnapshotRepository.GetLatestForAllAsync` now issues one indexed query per vehicle instead of a global
  `ORDER BY … LIMIT 2000`, and sync-run queries are bounded to the last 90 days (fixes a SharpCoreDB
  query stall on installs with history).
- `HomeAssistantPublisher` runs even when MQTT is not configured yet (idle tick), so enabling MQTT in the
  UI works without a restart.


### Changed

- **Toolchain**: the library, demo and test projects now target **.NET 11 (`net11.0`) with C# 15**
  (`LangVersion 15.0`); `global.json` pins SDK **11.0.101**. Repository-wide settings live in
  `Directory.Build.props`.
- NuGet dependencies moved to the 11.0.1 line for `Microsoft.Extensions.*` (the library keeps
  `System.IdentityModel.Tokens.Jwt` 8.22.0).
- Library version bumped to **2.0.0** because the target framework changed (the public API surface is
  unchanged; existing 1.x code compiles as-is against .NET 11).
- Live integration tests now **skip** (instead of failing) when `TOYOTA_USERNAME`/`TOYOTA_PASSWORD`
  are not set, so `dotnet test` is green offline.

### Added

- **`SharpToyotaClient.Dashboard`** — a self-hosted Blazor (interactive server) dashboard:
  - vehicle overview with charge gauge, ranges, odometer, lock/climate/charging state, open
    doors/windows, location link and data freshness;
  - trips page with date filtering, totals and CSV export;
  - statistics page with a server-rendered SVG range trend and weekly totals;
  - settings page with effective configuration, MQTT status and recent sync runs;
  - opt-in remote commands (lock/unlock, climate start/stop, charge now) behind
    `ENABLE_REMOTE_COMMANDS` with an explicit confirmation step.
- **SharpCoreDB persistence** (MPCoreDeveloper module) in a single encrypted `.scdb` file:
  `vehicles`, `vehicle_snapshots`, `trips`, `sync_runs`, `app_settings`, created idempotently at
  startup and guarded by one process-wide gate.
- **SafeWebCore** integration (MPCoreDeveloper module): Blazor/WebSocket CSP preset, nonce-based
  script/style policy, A+ headers, server-header removal.
- **Home Assistant MQTT discovery** via MQTTnet 5: sensors, binary sensors, device tracker and
  (opt-in) lock/switch/button entities, retained state topics and a Last-Will availability topic.
- Background `VehicleSyncService` (configurable interval, trip import every six hours, snapshot
  retention) and a JSON API (`/api/vehicles`, `.../latest`, `.../trips`, CSV, refresh, commands).
- Optional cookie login (`DASHBOARD_PASSWORD`) with constant-time password comparison.
- Container assets: multi-stage `Dockerfile` (non-root, `--healthcheck` probe), `.dockerignore`,
  `docker-compose.yml`, `.env.example`, and a Home Assistant add-on (`toyota_dashboard/` +
  `repository.yaml`) that reads `/data/options.json` directly.
- New test project `SharpToyotaClient.Dashboard.Tests` (37 offline tests: mapping, units, CSV,
  Home Assistant payloads, repositories against a temporary SharpCoreDB file, auth semantics).
- Spec Kit artefacts under `specs/001-toyota-dashboard/` (spec, plan, research, data model,
  contracts, quick start, tasks) and operator docs `docs/DASHBOARD.md`, `docs/DOCKER.md`,
  `docs/HOME_ASSISTANT.md`.

### Changed

- **SonarCloud cleanup — all open findings resolved:** refactored `AuthenticateAsync` (cognitive complexity 76 → ~6) and `MonitorDrivingTelemetryAsync` into focused helper methods (S3776); split the authentication-callback dispatcher into small helpers (`FillCallbackInput`, `IsCallbackType`, `SetFirstInput`, …) to stay under the complexity limit (S3776); replaced the duplicated `"application/json"` literal with a `JsonMediaType` constant (S1192); moved the `StartClimateControlAsync` overloads next to each other in both the interface and implementation (S4136); rewrote the nested ternary in `GetLockStatusAsync` (S3358) and rebuilt the door collection with a plain loop so the analyzer stops flagging `doors.Count > 0` as constant (S2583); dropped the overlapping default value from the `MyToyotaClient(ToyotaApiSettings, HttpClientHandler)` constructor (S3427); and explicitly annotated the public OneApp client key as non-secret for S6418. The demo app no longer uses hard-coded credential paths (S1075), uses `StringBuilder` for password input (S1643), simplifies a loop with `Where` (S3267), and is now a `static` class (S1118).
- `GetTripsAsync` now accepts an optional `TripQueryOptions` object instead of four loose parameters (`route`, `summary`, `limit`, `offset`), keeping the signature under the S107 parameter-count limit. Existing callers that pass `cancellationToken` by name remain source-compatible; the docs and demo were updated.
- Upgraded NuGet packages to latest stable (Microsoft.Extensions.* 10.0.11, System.IdentityModel.Tokens.Jwt 8.22.0, Microsoft.NET.Test.Sdk 18.9.0). xUnit remains on the v3 line (3.2.2) to keep the plain `dotnet test` (VSTest) workflow; the xUnit v3 4.0 line requires the Microsoft.Testing.Platform runner and is noted as a follow-up.
- Replaced the static `config.json`-backed `Constants` with injectable `ToyotaApiSettings` (endpoints/URLs/key now configurable via DI with baked-in defaults).
- TLS/SSL certificate validation is now **enabled by default**; opt out per client via `UseBypassSslValidation(true)` or `ToyotaClientOptions.BypassSslValidation`.
- Token-expiry timestamps now use UTC.
- Removed dead code: unused `PostAsync` helper and the unimplemented `IToyotaRestClient`/`ToyotaApiResponse`.
- Restored the **public** OneApp client key as `Constants.PUBLIC_API_KEY`. It is not a credential (it ships with the official Toyota app); the SonarCloud S6418 finding is explicitly suppressed with justification in the source, and the key remains overridable via `ToyotaApi:ApiKey` or the `TOYOTA_API_KEY` environment variable.
- Migrated the endpoints Toyota retired in **2026-07** (the old `/v1/global/remote/*` read routes are SigV4-fenced and return `APIGW-403 Unauthorized`):
  - `GetRemoteStatusAsync` now reads `GET /v1/vehicle/status` and returns the new directly-typed payload (`doors`/`windows` per component) instead of the old category/section/value blob.
  - Climate reads moved to `/v1/vehicle/climate-settings`, `/v1/vehicle/climate-status`; the wake moved to `/v1/remote/refresh-climate-status`.
  - Climate actuation moved to `POST /v2/remote/climate-control`.
  - `GetLockStatusAsync` now derives door lock/open states from the `/v1/vehicle/status` payload (the dedicated `/v1/global/remote/lock-status` route was retired).
  - Reworked the trips payload models: `payload` is now an object `{from, to, trips, summary, _metadata, route}` (trip `id`, `summary` with `startLat`/`startLon`/`startTs`/`endTs`, `scores`, `behaviours`, `hdc`, typed `route` points, pagination metadata) instead of the old flat list.
  - **Removed** the obsolete `GetVehicleAssociationAsync()` / `GetDrivingStatisticsAsync()` APIs (the backend returns HTTP 403 `APIGW-403`); their settings, models and tests were removed from the public surface.

### Added

- `ToyotaApiSettings` options class and `ToyotaApi` configuration section.
- Offline unit tests (settings defaults, DI registration, request building) that do not require live credentials.
- `RefreshRemoteStatusAsync()` — `POST /v1/remote/status` "wake" that mirrors the official MyT app before reading vehicle status (populates the gateway cache and reduces `429 APIGW-403`).
- `VehicleRemoteStatusRefreshEndpoint` setting (`/v1/remote/status`).
- **`MonitorDrivingTelemetryAsync()`** — adaptive battery SOC/range + geo-location monitor. Polls fast while driving (optional wake), moderate while charging, and minimal — reading cached gateway data and **never waking the vehicle** — while parked, protecting the 12V battery when the car isn't on a charger.
- `SendChargingCommandAsync()` — charging commands via `POST /v1/global/remote/electric/command` (`CHARGE_NOW` / `RESERVE_CHARGE` / `SET_CHARGING_TIME`).
- `StartClimateControlAsync(vin, ClimateControlSettings)` — full preset body for `POST /v2/remote/climate-control`; request bodies now omit `null` members. Richer EV payload (`fuelLevel`, `fuelRange`, `lastUpdateTimestamp`, `remainingChargeTime`, `nextChargingEvent`, …).

### Fixed

- Duplicate/private request plumbing consolidated into a single `SendCoreAsync` helper; request/response objects are disposed.
- A missing or explicitly-emptied API key now throws a clear configuration exception instead of silently omitting the `x-api-key` headers and surfacing a confusing `401 Unauthorized` from the gateway.

## [1.1.0] - 2025-06-29

### Added

- **Trips API** — `GetTripsAsync()` to retrieve trip history with date range, route, and summary options
- **Climate Control** — `GetClimateSettingsAsync()`, `GetClimateStatusAsync()`, `RefreshClimateStatusAsync()`, `StartClimateControlAsync()`, `StopClimateControlAsync()`
- **Remote Commands** — `SendRemoteCommandAsync()` with `RemoteCommandType` enum supporting door lock/unlock, engine start/stop, hazard lights, headlights, and trunk
- **Vehicle Association** — `GetVehicleAssociationAsync()` for authenticated user's vehicle associations
- **Driving Statistics** — `GetDrivingStatisticsAsync()` for eco-scores, fuel consumption, and driving metrics
- **Lock Status** — `GetLockStatusAsync()` for door, trunk, and window lock states
- Response models for all new endpoints
- `SendRequestWithBodyAsync` helper for POST requests with JSON payloads
- Integration tests for all new API methods
- Unit test for `RemoteCommandType` enum values
- OSS directory structure with `docs/`, `CONTRIBUTING.md`, `SECURITY.md`, `CHANGELOG.md`
- GitHub issue and PR templates

### Changed

- Upgraded test project to xUnit v3 (removed xUnit v2 workarounds)
- Removed unused `Microsoft.CodeAnalysis.*` testing packages from test project

## [1.0.0] - 2025-06-28

### Added

- Initial release
- Toyota Connected Services authentication (OpenID Connect flow with ForgeRock AM)
- Token caching with automatic refresh
- Fluent client configuration (`UseCredentials`, `UseLogger`, `UseTimeout`, `UseTokenCaching`)
- **Vehicles** — `GetVehiclesAsync()` to list all vehicles on the account
- **Electric Status** — `GetElectricAsync()` for battery level, charging status, EV range
- **Electric Realtime** — `GetElectricRealtimeStatusAsync()` to trigger live status from vehicle
- **Location** — `GetLocationAsync()` for GPS coordinates and display name
- **Health Status** — `GetHealthStatusAsync()` for engine oil and warning indicators
- **Telemetry** — `GetTelemetryStatusAsync()` for odometer and distance-to-empty
- **Notifications** — `GetNotificationsAsync()` for notification history
- **Remote Status** — `GetRemoteStatusAsync()` for combined remote vehicle status
- **Service History** — `GetServiceHistoryAsync()` for maintenance records
- Comprehensive response models for all Toyota API endpoints
- Console demo application with interactive credential input
- Unit and integration test suite

[Unreleased]: https://github.com/MPCoreDeveloper/SharpToyotaClient/compare/v1.1.0...HEAD
[1.1.0]: https://github.com/MPCoreDeveloper/SharpToyotaClient/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/MPCoreDeveloper/SharpToyotaClient/releases/tag/v1.0.0
