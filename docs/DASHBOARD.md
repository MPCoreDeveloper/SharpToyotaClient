# The dashboard

A self-hosted web UI for the Toyota Connected Services API, built on the `SharpToyotaClient` library
in this repository. Inspired by [myvehicle-dashboard-for-toyota](https://github.com/stone17/myvehicle-dashboard-for-toyota),
implemented in modern C# instead of Python.

> **Documentation map:** [manual PDF (NL)](SharpToyotaDashboard-Manual-1.7.0.pdf) ·
> [manual PDF (EN)](SharpToyotaDashboard-Manual-EN-1.7.0.pdf) ·
> [Dutch manual](MANUAL.md) · [English manual](MANUAL-EN.md) · [architecture](DASHBOARD-ARCHITECTURE.md) ·
> [HTTP API](DASHBOARD-API.md) · [configuration](CONFIGURATION.md) ·
> [troubleshooting](TROUBLESHOOTING.md) · [development](DEVELOPMENT.md)

## Why this shape

| Concern | Choice | Why |
|---------|--------|-----|
| UI | Blazor Web App, interactive **server** | No WASM download, no Node build, live updates over SignalR |
| Storage | **SharpCoreDB** (MPCoreDeveloper) | One encrypted `.scdb` file, AES-256-GCM, no SQLCipher binaries |
| Security headers | **SafeWebCore** (MPCoreDeveloper) | A+ headers + nonce-based CSP in one line, plus diagnostics |
| Toyota API | **SharpToyotaClient** (this repo) | The library this dashboard exists to showcase |
| Home Assistant | MQTT discovery (MQTTnet 5) | Zero YAML in HA, works with Mosquitto out of the box |
| Route planning | BRouter (keyless) + Open-Meteo forecast | Range predicted from the car's own measured consumption, weather and elevation |
| Deployment | Single container, `/data` volume | Raspberry Pi / NAS / Home Assistant app friendly |

## Route plan API (spec 003, phase 1)

`POST /api/vehicles/{vin}/plan` answers "does this car make it, and under which conditions?" for an
origin, a destination and up to five waypoints. It combines:

- a route with an **elevation profile** and per-way speed limits from BRouter (keyless) or
  OpenRouteService (`ROUTING_API_KEY`);
- the **forecast temperature and wind** along the route at the estimated passing time, from the
  Open-Meteo hourly API (about eight sample points, one request);
- the vehicle's **own measured consumption**: the speed and temperature buckets that the Energy page
  already builds from the trip history, with the EV profile reference as the fallback.

The response reports distance, duration, energy, average consumption, arrival SOC, the reserve test,
a per-leg breakdown (speed limit, road class, climb/descent, temperature, headwind) and warnings.
Nothing is stored and no schedule is polled; routes are cached in memory for `PLANNING_CACHE_MINUTES`
so repeated plans do not hammer the provider.

| Variable | Default | Meaning |
|----------|---------|---------|
| `PLANNING_PROVIDER` | `brouter` | `brouter`, `openrouteservice` or `off` |
| `PLANNING_PROFILE` | provider default | `car-eco` for BRouter, `driving-car` for ORS |
| `PLANNING_BASE_URL` | provider host | Self-hosted BRouter or a proxy |
| `ROUTING_API_KEY` | empty | OpenRouteService key (never sent to BRouter) |
| `PLANNING_RESERVE_SOC` | `10` | Default arrival reserve in percent |
| `PLANNING_MASS_KG` | `1950` | Mass used for the climb term |
| `PLANNING_CDA` | `0.75` | Drag area for the wind term |
| `PLANNING_CACHE_MINUTES` | `10` | Route cache lifetime |

Charging stops (DC on long trips), the planner page and self-calibration are phases 2-4; see
[`specs/003-route-planner`](../specs/003-route-planner/plan.md).

## Pages

- **Overview** (`/`) — one card per vehicle: charge gauge, ranges, odometer, lock/climate/charging
  badges, open doors and windows, map link, data freshness, manual refresh and (opt-in) commands with
  an explicit confirmation step.
- **Energy** (`/energy`) — EV energy accounting: kWh/100 km, charging sessions with measured or
  estimated loss, cost per session and per 100 km, the energy budget (driving / climate / standby /
  charging loss), AC vs DC loss and peak power, daily bars, a monthly table, efficiency by ambient
  temperature and average speed, an estimated full-range battery-health trend, a per-session
  charging curve (power against SOC) and a live ETA to 80%/100%.
- **Trips** (`/trips`) — date filter, totals, table with route links, CSV download and a route map:
  pick "Map" on a row to draw the stored GPS track over OpenStreetMap tiles, with start/end markers,
  the track length and the required OSM attribution.
- **Planner** (`/planner`) — range plan for a planned trip: pick the car, enter coordinates (or take
  the car's current position), a departure time, the start SOC, the reserve and whether climate runs.
  The page shows distance, energy, arrival SOC, the reserve verdict, the charging stops with their
  power and minutes, per-leg details with headwind, the SOC curve with the reserve line and the route
  on the OSM map. The estimate uses this car's measured speed and temperature buckets plus the
  forecast wind and the elevation profile; warnings say when a part of the input is missing.
- **Statistics** (`/statistics`) — daily range trend, weekly trip totals, a service reminder estimated
  from the odometer trend (`SERVICE_INTERVAL_KM`, default 15 000 km) and recurring routes: trips whose
  start and end points lie within 500 m of each other, compared by distance, duration and consumption.
- **Settings** (`/settings`) — effective configuration (never secrets), MQTT status, recent sync runs,
  integration endpoint list.
- **Login** (`/login`) — only when `DASHBOARD_PASSWORD` is set.

## UI screenshots

The root README contains the UI client gallery. The files live in
[`screenshots/`](screenshots/): dark, light and high-contrast captures from a live vehicle in English.
VIN and location links are redacted in the published images.

## Themes, responsiveness and languages

The layout is a responsive cockpit shell: a sticky sidebar on desktop, an off-canvas drawer below
900 px, and Bootstrap-style cards, metric grids, tables and buttons. Navigation links stay relative,
so the shell keeps working below a Home Assistant ingress prefix.

The theme selector in the top bar offers **System**, **Dark**, **Light** and **High contrast**. The
choice is stored in the `dashboard.theme` cookie and rendered on `<html data-theme="…">` by the server;
there is no theme flash. `System` follows the operating system, while high contrast switches to
black/white/yellow tokens, 2 px borders and a yellow focus ring. Focus-visible styles and
`prefers-reduced-motion` are handled in `wwwroot/app.css`.

Five languages ship as embedded gettext Portable Object catalogs:

| Code | Language | File |
|------|----------|------|
| `en` | English (default/fallback) | `Localization/Resources/en.po` |
| `nl` | Nederlands | `Localization/Resources/nl.po` |
| `de` | Deutsch | `Localization/Resources/de.po` |
| `fr` | Français | `Localization/Resources/fr.po` |
| `es` | Español | `Localization/Resources/es.po` |

`AddDashboardLocalization` registers `RequestLocalization` with `CookieRequestCultureProvider`
first and `AcceptLanguageHeaderRequestCultureProvider` second. With no cookie, the browser's
`Accept-Language` decides; unsupported languages fall back to English. The language picker posts to
`/preferences/culture`, writes `.AspNetCore.Culture` for one year and redirects to the same local
page. The theme picker uses the same pattern at `/preferences/theme`. The selected UI culture also
sets `<html lang>` and the culture used by `ToString("d MMM …")` formatting.

To add a language, copy `en.po`, translate the `msgstr` values, keep the `{0}` placeholders intact,
add the code/native name to `DashboardLocalizer.Cultures`, and include the new culture in the
localization options. The catalog is embedded automatically by the `Localization\Resources\*.po`
item in the dashboard project.

## Request pipeline

```
Kestrel → ForwardedHeaders → SafeWebCore (CSP nonce, A+ headers)
        → Authentication/Authorization (optional cookie login)
        → Antiforgery → static assets → endpoints
        → Blazor interactive server components
```

## Background work

Two hosted services keep the data fresh and Home Assistant in sync:

- `VehicleSyncService` runs `SyncCoordinator.RunCycleAsync` every `SYNC_INTERVAL_MINUTES` (default 5).
  A cycle reads the account's vehicles, fetches electric/telemetry/location/status/climate per
  vehicle, stores one snapshot, imports trips every six hours, prunes old snapshots and writes a
  `sync_runs` audit row. Failures never drop stored data.
- The same cycle calls `EvAnalyticsService.RefreshAsync`, which rebuilds charging sessions and trip
  energy from the snapshots, applies wallbox/manual meter readings and caches the period report.
- `HomeAssistantPublisher` publishes discovery + state over MQTT, handles command topics and publishes
  `offline` on shutdown.

The same coordinator powers the manual refresh in the UI and `/api/vehicles/{vin}/refresh`, so the UI
and Home Assistant always show the same snapshot.

## Data

Encrypted SharpCoreDB file with the core tables (`vehicles`, `vehicle_snapshots`, `trips`,
`sync_runs`, `app_settings`) plus the derived EV tables (`energy_sessions`,
`energy_session_overrides`, `trip_energy`, `meter_readings`, `ambient_temperatures`). The schema is
applied idempotently at startup; see
[`specs/001-toyota-dashboard/data-model.md`](../specs/001-toyota-dashboard/data-model.md).

A single `IDatabase` instance is created at startup and every query goes through one semaphore in
`DashboardDatabase`, which keeps the page-oriented store predictable under Blazor's concurrent
renders.

### Why every query is bounded

The dashboard uses SharpCoreDB's **single-file** layout (one `.scdb` file). In that layout
`CREATE INDEX` is persisted in the catalogue but **no physical index is built** — see
[`SINGLE_FILE_SQL_LIMITATIONS.md`](https://github.com/MPCoreDeveloper/SharpCoreDB/blob/master/docs/storage/SINGLE_FILE_SQL_LIMITATIONS.md).
A `WHERE vin = … ORDER BY captured_utc DESC LIMIT 1` is therefore a table scan plus a sort.

Measured against SharpCoreDB 2.3.21 on Windows 11 (.NET 11), 30 000 snapshots, three runs per case:

| Query | Declared `(vin, captured_utc)` index | Same table, no index |
|---|---|---|
| `WHERE vin = @vin AND captured_utc = @captured` (1 row) | 185-225 ms | 132-157 ms |
| `WHERE vin = @vin ORDER BY captured_utc DESC LIMIT 1` | 160-199 ms | 162-203 ms |
| `WHERE id = @id` (primary key, 1 row) | < 1 ms | < 1 ms |

The declared index changes nothing because single-file storage does not implement one; the primary
key does answer in constant time. That is why every reader here stays bounded (one indexed-looking
predicate per vehicle, explicit `LIMIT`, 30-day windows, daily aggregation in code, retention
pruning): cost is proportional to rows scanned, not to the result size. It also explains the
`GetLatestForAllAsync` change in 2.1.0 (one bounded query per vehicle instead of a global
`ORDER BY … LIMIT 2000`).

## EV energy model

Toyota does not expose energy counters: the electric payload has SOC %, range, charging status and
remaining charge time. The dashboard therefore derives every kWh figure from the usable battery
capacity (Settings, or `EV_BATTERY_CAPACITY_KWH`):

- **Battery energy** = ΔSOC % ÷ 100 × usable kWh.
- **Charging session** = a run of snapshots with an active charging status, closed by the first
  non-charging snapshot (or a gap of more than six hours). Battery energy is the SOC delta; average
  and peak power come from the snapshot intervals; AC/DC is inferred at ≥ 30 kW.
- **Metered energy** = delta of a cumulative wallbox counter (`toyota/<vin>/input/charger_energy` or
  a manual reading per session). With a counter, `loss = metered − battery` and
  `efficiency = battery / metered`; without one, metered energy is `battery / efficiency` and the
  session is labelled `estimated`.
- **Trip energy** = SOC change between the last snapshot before the trip and the first one after it,
  accepted only when it implies 3–60 kWh/100 km; otherwise distance × the profile reference (18.3
  kWh/100 km for the bZ4X, 19.4 for the Launch Edition, 18.0 without a profile) is used and the row is
  marked `estimate`.
- **Energy budget** = driving (trip energy) + climate/standby (SOC drops while parked, split by
  climate state) + charging loss. That surfaces vampire drain and preconditioning separately, which
  route planners do not show.
- **Temperature/speed buckets** group trips by the nearest ambient reading within six hours and by
  average speed.
- **Estimated full range** = median of `range ÷ SOC%` for samples between 20% and 95% SOC; a slow
  decline over months is an early battery-degradation signal. The Energy page also shows the monthly
  medians with sample counts and the change since the first month.
- **EV profile** — Settings stores a per-vehicle profile (`energy.profile.<VIN>`). Automatic mode
  detects the base model (bZ4X, bZ4X Touring, C-HR+) and supplies usable/gross capacity, reference
  consumption and maximum AC/DC power. Picker-only presets cover the 2022 1-phase 6.6 kW and 3-phase
  11 kW cars, the 2025+ 57.7/73.1 kWh batteries with 11 or 22 kW AC, the Touring 74.7 kWh and the
  C-HR+ 57.7/77 kWh (including AWD). A per-vehicle capacity always wins; the profile only makes the
  first report useful without configuration.
- **Charging curve** — for each session the dashboard derives the battery power between consecutive
  snapshots and plots it against SOC (`GET /api/vehicles/{vin}/charging/{sessionId}/curve`). On a bZ4X
  this shows the DC taper above ~60–70%; AC curves are coarser because the car reports SOC in 1% steps.

Limits: 1% SOC resolution makes very short trips noisy, hence the two trip-energy methods; session
detection uses at most 120 days of snapshots (older sessions remain stored), and everything is derived
in the background sync, never in a Toyota call from the browser.

## JSON API

| Endpoint | Purpose |
|----------|---------|
| `GET /healthz` | liveness (anonymous) |
| `GET /api/vehicles` | stored vehicles |
| `GET /api/vehicles/{vin}/latest` | newest snapshot |
| `GET /api/vehicles/{vin}/trips?from=&to=&limit=` | trips in a date range |
| `GET /api/vehicles/{vin}/trips.csv` | CSV export (includes `energy_kwh`, `kwh_per_100km`) |
| `GET /api/vehicles/{vin}/energy?days=30` | EV report: summary, budget, sessions, buckets, daily |
| `GET /api/vehicles/{vin}/charging/sessions?days=90` | charging sessions |
| `GET /api/vehicles/{vin}/charging/{sessionId}/curve` | charging curve (SOC + power per snapshot) |
| `POST /api/vehicles/{vin}/charging/{sessionId}/meter` | `{ "meterKwh": 42.1 }` manual meter reading |
| `POST /api/vehicles/{vin}/energy/charger` | `{ "kwh": 12345.6, "source": "charger" }` cumulative counter |
| `POST /api/vehicles/{vin}/energy/ambient` | `{ "tempC": 7.5 }` ambient temperature reading |
| `POST /api/vehicles/{vin}/refresh?wake=true` | manual refresh, 60 s per-vehicle throttle |
| `POST /api/vehicles/{vin}/commands` | `lock`, `unlock`, `climate_start`, `climate_stop`, `charge_now` |

Full contract: [`specs/001-toyota-dashboard/contracts/http-api.md`](../specs/001-toyota-dashboard/contracts/http-api.md).

## Master key and stored credentials

- **Master key**: `SHARPCOREDB_PASSWORD` → add-on option → `<data>/master.key` (0600, generated or
  remembered) → unlock page. `/healthz` reports the origin (`Environment`, `Configuration`, `KeyFile`,
  `GeneratedKeyFile`, `Missing`); a `Missing` key means the app runs locked and only `/unlock`, `/healthz`,
  `/auth/*` and static assets answer (`/api/*` returns `423 Locked`).
- **Credentials**: the Toyota account and MQTT settings can be saved in Settings. They live in
  `app_secrets` inside the encrypted `.scdb`; the password values get an extra AES-256-GCM layer
  (PBKDF2-SHA256, 210 000 iterations, per-install salt) so a copied row is useless.
- **Precedence**: dashboard (DB) → environment → configuration/add-on → `TOYOTA_CREDENTIALS_DIR`
  (development only, ignored in Production).
- **Live updates**: `ToyotaSession` rebuilds its client when the credential fingerprint changes and
  `MqttConnection` reconnects when the broker fingerprint changes — no restart.

## Security posture

- SafeWebCore `BlazorWebSocket` preset (A+ headers, CSP Level 3 with nonce + `strict-dynamic`),
  with three documented relaxations: Trusted Types are off (Blazor is not Trusted-Types compliant),
  `base-uri 'self'` (Blazor emits `<base href="/">`) and `img-src` allows
  `https://tile.openstreetmap.org` for the route map.
- No third-party assets besides those map tiles. They are the only request that leaves the container
  besides Toyota and MQTT: opening a route tells OpenStreetMap roughly where the trip took place.
  `MAP_TILES=false` removes the CSP exception and renders the track without a background map.
  There are no inline styles anywhere (the CSP's `style-src` has no `'unsafe-inline'`): the battery
  gauge is an SVG ring and the bars are `<progress>` elements.
- Optional cookie login (single password, constant-time comparison, 12 h sliding expiry).
- Remote commands are opt-in and require a confirmation step in the UI and `ENABLE_REMOTE_COMMANDS`
  in the API.
- Credentials can be entered in the UI and are stored in the encrypted database with an extra AES-GCM
  layer; environment variables remain supported and are overridden by UI values. Passwords are write-only
  and never logged.
- The database master password comes from `SHARPCOREDB_PASSWORD`, the add-on option, a generated
  `master.key` (0600) or the unlock screen; see [DOCKER.md](DOCKER.md#master-password-database-encryption).

## Local development

```powershell
# Reads the Toyota account from C:\Credentials (Development only) and stores data in %TEMP%.
.\scripts\run-dashboard-dev.ps1
```

The script sets `ASPNETCORE_ENVIRONMENT=Development`, `TOYOTA_CREDENTIALS_DIR` and
`DASHBOARD_DATA_DIR`; the database master password is generated into `<data>/master.key` on first start.
Override the paths with `-CredentialsDir`, `-DataDir` or `-Url`.

```powershell
$env:SHARPCOREDB_PASSWORD = "local-dev-password-please-change"
$env:DASHBOARD_DATA_DIR   = "$env:TEMP\toyota-dash-data"
dotnet run --project src/SharpToyotaClient.Dashboard
```

Without Toyota credentials the dashboard still starts: it shows a setup hint, `/healthz` reports
`degraded` and every sync cycle is recorded as failed with a clear message.

```bash
dotnet test tests/SharpToyotaClient.Dashboard.Tests
```

## Not affiliated with Toyota

Independent community project; all product names and trademarks belong to their owners.
