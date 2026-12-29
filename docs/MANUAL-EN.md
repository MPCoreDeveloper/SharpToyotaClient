# 1. Introduction

**SharpToyotaDashboard** is a self-hosted dashboard for Toyota Connected Services with an
**electric-first** focus. It reads your car's status through the MyToyota API, stores the history
encrypted and turns it into insights the official app does not provide: kWh per trip, charging loss,
an energy budget, charging curves and a battery-health trend.

This guide uses the **Toyota bZ4X** as the example. The dashboard works with any Toyota that exposes
usable EV data through the MyToyota/Connected Services API; the selected EV profile only supplies
sensible defaults (usable battery capacity, reference consumption and maximum charging power).

> **In short.** No legacy fuel figures: measure and calculate with state of charge (SOC), battery
> capacity, charging times and actual charging energy. That shows what a trip costs, where energy
> goes and how much is lost between the charger and the battery.

## 1.1 Who this is for

- EV drivers who want more than SOC, range and a charging status.
- bZ4X drivers who want to track real consumption, the DC charging curve and charging loss.
- Home Assistant users who want the car as a device with sensors and a complete JSON dump.
- Self-hosters with a Raspberry Pi, NAS or small server and Docker/Compose.
- Developers who want to extend the .NET client and Blazor dashboard.

## 1.2 What it is and is not

| It is | It is not |
|-------|-----------|
| A self-hosted web app in one container | A route planner such as ABRP |
| A measured/calculated energy accounting based on SOC | A BMS readout with real kWh counters |
| A Home Assistant device through MQTT discovery | An official Toyota product |
| A dashboard for one or more vehicles on one account | A multi-tenant SaaS platform |
| An archive with encrypted history | A replacement for the MyToyota app for lock/horn |

## 1.3 Status and disclaimer

This is an independent community project. It is **not** affiliated with, approved by or supported by
Toyota Motor Corporation. Toyota may change endpoints, limits or fields; use the dashboard within the
terms of your Toyota account and respect rate limits. The authors are not responsible for damage,
blocked accounts or incorrect calculations.

# 2. Features at a glance

## 2.1 EV-first dashboard

- **No petrol/ICE fields** in the UI, JSON API, CSV export or MQTT discovery.
- Live SOC, range, charging status, remaining time, climate, lock state, doors/windows and location.
- Multiple vehicles on one account, each with its own history, profile and MQTT device.
- Optional remote commands (lock, climate, `charge_now`) that are **off** by default.

## 2.2 Energy and charging

| Feature | What you see |
|---------|--------------|
| Consumption | kWh/100 km per period, per month and per trip |
| Charging sessions | Start/end SOC, duration, battery kWh, metered kWh, loss, efficiency, average/peak power, AC/DC, cost |
| Charging loss | Measured through a wallbox counter or manual reading; otherwise honestly labelled as an estimate |
| Energy budget | Split across driving, climate, standby/vampire drain and charging loss |
| Charging curve | Power against SOC per session; on a bZ4X the DC taper is visible |
| Charging time | Live estimate to 80% and 100% based on the current average power |
| Temperature | Consumption in temperature buckets, using an external ambient temperature via MQTT |
| Speed | Consumption in speed buckets based on average trip speed |
| Battery condition | Estimated full range per month (median) and the change since the first month |
| Cost | Per session and per 100 km with a configurable €/kWh |

## 2.3 EV profiles (bZ4X, bZ4X Touring, C-HR+)

Toyota does not expose the trim, wheels, roof or on-board charger through the API. In
**Settings → EV energy** you therefore choose a profile per car; **Automatic** uses the model name and
model year (a 2025+ bZ4X defaults to 73.1 kWh / 11 kW). A profile fills the usable battery capacity,
reference consumption and maximum AC/DC charging power. The capacity field remains editable: a
calibrated value wins from the profile.

| Profile | Usable | Gross | AC | DC | Reference |
|---------|--------|-------|----|----|-----------|
| bZ4X 2022–2024 (automatic) | 64.0 kWh | 71.4 kWh | 11 kW · 3-phase | 150 kW | 18.3 |
| bZ4X 2022–2024 · 1-phase | 64.0 kWh | 71.4 kWh | 6.6 kW · 1-phase | 150 kW | 18.3 |
| **bZ4X 2022 Launch Edition · 20" · glass roof** | **64.0 kWh** | **71.4 kWh** | **6.6 kW · 1-phase** | **150 kW** | **19.4** |
| bZ4X 2022 Launch Edition · 20" · glass roof · 3-phase | 64.0 kWh | 71.4 kWh | 11 kW · 3-phase | 150 kW | 19.4 |
| bZ4X 2022–2024 AWD | 64.0 kWh | 71.4 kWh | 11 kW · 3-phase | 150 kW | 18.6 |
| bZ4X 2025+ · 57.7 kWh | 54.0 kWh | 57.7 kWh | 11 kW · 3-phase | 150 kW | 17.7 |
| bZ4X 2025+ · 73.1 kWh · 11 kW | 69.0 kWh | 73.1 kWh | 11 kW · 3-phase | 150 kW | 17.9 |
| bZ4X 2025+ · 73.1 kWh · 22 kW | 69.0 kWh | 73.1 kWh | 22 kW · 3-phase | 150 kW | 17.9 |
| bZ4X 2025+ AWD · 73.1 kWh · 22 kW | 69.0 kWh | 73.1 kWh | 22 kW · 3-phase | 150 kW | 18.4 |
| bZ4X Touring 2026 | 71.0 kWh | 74.7 kWh | 11 kW · 3-phase | 150 kW | 17.8 |
| bZ4X Touring 2026 AWD · 22 kW | 71.0 kWh | 74.7 kWh | 22 kW · 3-phase | 150 kW | 18.4 |
| C-HR+ · 57.7 kWh | 54.0 kWh | 57.7 kWh | 11 kW · 3-phase | 150 kW | 16.6 |
| C-HR+ · 77 kWh · 11 kW | 72.0 kWh | 77.0 kWh | 11 kW · 3-phase | 150 kW | 16.7 |
| C-HR+ · 77 kWh · 22 kW | 72.0 kWh | 77.0 kWh | 22 kW · 3-phase | 150 kW | 16.7 |
| C-HR+ AWD · 77 kWh · 22 kW | 72.0 kWh | 77.0 kWh | 22 kW · 3-phase | 150 kW | 18.7 |

The reference is the measured EV Database average in kWh/100 km. The **Launch Edition** uses the
Enode annual calibration of 19.4 kWh/100 km with 20-inch wheels and glass roof. The 22 kW charger is a
high-grade option: on the bZ4X 73.1 kWh and the C-HR+ 77 kWh. The 57.7 kWh Icon and lower trims have
11 kW.

> Sources: Toyota bZ4X technical specifications (2022, 2025, 2026) and C-HR+ (2026), supplemented
> with EV Database specifications for the European market (MY22–24, MY25 and MY26).

> **64 kWh is usable, not gross.** The first bZ4X has a 71.4 kWh gross pack and about 64 kWh usable.
> There is no bZ4X with 64 kWh gross. The **77 kWh** is the gross C-HR+ battery (72 kWh usable); the
> bZ4X facelift has 57.7 or 73.1 kWh gross and the Touring 74.7 kWh gross.
>
> Toyota offers a **1-phase 6.6 kW** or **3-phase 11/22 kW** charger. A separate 2-phase specification
> does not exist; choose 1-phase for early cars and 3-phase for later or higher trims.

## 2.4 Home Assistant and API

- MQTT discovery: automatically one device per car with EV sensors.
- **Full JSON dump** on `toyota/<vin>/state` (retained) for templates and Node-RED.
- Input topics for charger meter, ambient temperature and electricity price.
- JSON API for vehicles, snapshots, trips, energy, sessions, charging curves and commands.
- CSV export of trips with `energy_kwh` and `kwh_per_100km`.

## 2.5 Operations

- One container with a non-root app process, `/data` volume, health check, A+ security headers.
- Multi-arch image (`linux/amd64`, `linux/arm64`) on GHCR.
- Home Assistant add-on using the same image.
- Encrypted SharpCoreDB database; credentials encrypted with an extra layer.
- Optional login with one dashboard password.

# 3. Architecture at a glance

## 3.1 Components

```text
                    +-----------------------------+
                    |  Toyota Connected Services  |
                    +--------------+--------------+
                                   | HTTPS (JSON)
                                   v
                    +-----------------------------+
                    |  SharpToyotaClient (C#)     |
                    |  login, tokens, endpoints   |
                    +--------------+--------------+
                                   |
                                   v
+------------------+    +-----------------------------+    +----------------------+
| Blazor Server UI |<-->|  SyncCoordinator            |<-->|  SharpCoreDB (.scdb) |
| Home / Energy    |    |  status, trips, retention   |    |  AES-256-GCM         |
| Trips / Stats    |    +--------------+--------------+    +----------------------+
| Settings         |                   |
+------------------+                   v
                          +-----------------------------+
                          |  EvAnalyticsService         |
                          |  sessions, kWh, loss,       |
                          |  budget, curves, cache      |
                          +--------------+--------------+
                                         |
                                         v
                          +-----------------------------+
                          | HomeAssistantPublisher      |
                          | discovery, state, JSON dump |
                          +--------------+--------------+
                                         | MQTT
                                         v
                          +-----------------------------+
                          | Mosquitto -> Home Assistant |
                          +-----------------------------+
```

## 3.2 Main components

| Component | Responsibility |
|-----------|----------------|
| `SharpToyotaClient` | Toyota login, tokens, endpoints and models |
| `SyncCoordinator` | One cycle: vehicles, snapshots, trips, retention, audit |
| `VehicleSyncService` | Background timer (default every 5 minutes) |
| `SnapshotRepository` | Point-in-time status, energy history and daily trend |
| `TripRepository` | Trips, routes and weekly statistics |
| `EvEnergy` | Pure calculations: sessions, kWh, loss, budget, buckets, curve, trend |
| `EvAnalyticsService` | Orchestrates analyses, writes derived tables, caches reports |
| `EnergyRepository` | Sessions, trip energy, meter readings, temperatures, overrides |
| `HomeAssistantPublisher` | MQTT discovery, states, JSON dump and input topics |
| `DashboardDatabase` | One encrypted database instance behind one semaphore |
| `SafeWebCore` | CSP nonce, HSTS, A+ headers and diagnostics |

## 3.3 One synchronisation cycle

1. Check the Toyota session and sign in again when needed.
2. Fetch vehicles and upsert them into `vehicles`.
3. Per vehicle, fetch electric status, telemetry, location, doors/windows and climate.
4. Store one snapshot (only when there is usable data).
5. Import trips when the last trip sync is older than six hours.
6. `EvAnalyticsService.RefreshAsync` rebuilds charging sessions and trip energy.
7. Prune old snapshots, sessions, meter readings and temperatures according to retention.
8. Write one `sync_runs` audit row.
9. MQTT publishing and the UI react to `CycleCompleted`.

Errors in Toyota, MQTT or the analysis must never delete stored data; they are logged and the next
cycle tries again.

## 3.4 Why SharpCoreDB and why the warm-up?

The database is one encrypted `.scdb` file without native dependencies. SharpCoreDB does not build
physical indexes in the single-file layout, so every dashboard query is deliberately **bounded**: per
vehicle, with a `LIMIT`, inside a window and with retention.

SharpCoreDB loads a table cache lazily on the first read. If that first read happens inside Blazor's
renderer synchronisation context, the loader can wait on its own continuation (deadlock). Therefore
`DashboardSchema.Apply` reads every table once when the database opens, outside the UI context. That is
not a performance trick but a correctness measure.

## 3.5 Caching and background work

- Energy reports are cached for 45 seconds per vehicle/period.
- A manual refresh or a new meter reading invalidates the cache immediately.
- The MQTT publisher uses the same cache, so HA sees the same figures as the UI.
- The UI never makes a direct Toyota call; everything comes from the database.

# 4. Installation

## 4.1 Requirements

| Requirement | Recommended |
|-------------|-------------|
| Docker | Docker Engine or Docker Desktop |
| Docker Compose | v2 (`docker compose`) |
| Host | amd64 or arm64 (Raspberry Pi 4/5 with 64-bit OS, NAS, mini-PC) |
| RAM | 512 MB minimum, 1 GB comfortable |
| Disk | 1 GB plus history; snapshots grow with sync frequency |
| Toyota account | MyToyota / Toyota Connected Services Europe |
| MQTT | Optional: Mosquitto or another broker |
| Network | Outbound HTTPS to Toyota; optional MQTT to your broker |

## 4.2 Published image

The image is public on GitHub Container Registry and multi-arch:

```bash
docker pull ghcr.io/mpcoredeveloper/sharp-toyota-dashboard:latest
```

| Tag | Meaning |
|-----|---------|
| `latest` | newest build of `master` |
| `1.7.0` | version from the dashboard csproj |
| `sha-<commit>` | immutable build of one commit |

The multi-arch index (amd64 + arm64) has digest
`sha256:c7d855b99cd82ad1fccaac2968d2f5bc6b6e76805fb0bdaa3910a097dab9e458`.
The package is public; no registry login is needed to run it.

## 4.3 Docker Compose

Create a directory containing `compose.yaml` and `.env`:

```yaml
services:
  toyota-dashboard:
    image: ghcr.io/mpcoredeveloper/sharp-toyota-dashboard:latest
    container_name: toyota-dashboard
    restart: unless-stopped
    ports:
      - "8080:8080"
    volumes:
      - toyota-data:/data
    env_file:
      - .env
    environment:
      HOMEASSISTANT__MQTT__HOST: mosquitto
      HOMEASSISTANT__MQTT__PORT: "1883"
      HOMEASSISTANT__MQTT__DISCOVERY_PREFIX: homeassistant
      HOMEASSISTANT__MQTT__BASE_TOPIC: toyota
    healthcheck:
      test: ["CMD", "dotnet", "SharpToyotaClient.Dashboard.dll", "--healthcheck"]
      interval: 30s
      timeout: 6s
      retries: 3
      start_period: 25s
    security_opt:
      - no-new-privileges:true

volumes:
  toyota-data:
```

The named volume keeps the non-root ownership from the image. For a host directory, `chown` it to
`1654:1654` first.

`.env`:

```env
TOYOTA_USERNAME=you@example.com
TOYOTA_PASSWORD=your-password
SHARPCOREDB_PASSWORD=change-me-to-a-long-random-string
# Optional:
# DASHBOARD_PASSWORD=your-ui-password
# EV_BATTERY_CAPACITY_KWH=64
# ELECTRICITY_PRICE_PER_KWH=0.30
# EV_AC_EFFICIENCY=88
# EV_DC_EFFICIENCY=95
```

Start:

```bash
docker compose up -d
docker compose logs -f
```

Then open <http://localhost:8080>.

> **Note:** the Home Assistant image has a tiny entrypoint that fixes `/data` ownership and then runs
> the app as the non-root `app` user; Docker Compose uses the named volume `toyota-data`. The app
> writes only to `/data`. Without
> `SHARPCOREDB_PASSWORD` the app generates a `master.key` in `/data`; with your own password the key
> stays outside the data volume. Keep that password safe: without it the database cannot be opened.

## 4.4 Home Assistant app (add-on)

1. Home Assistant → **Settings → Apps → Install app → ⋮ → Repositories** (older releases: **Settings →
   Add-ons → Add-on store → ⋮ → Repositories**).
2. Add the repository URL: `https://github.com/MPCoreDeveloper/SharpToyotaClient`.
3. Install **Sharp Toyota Dashboard** (version 1.7.0 or newer).
4. On the **Configuration** tab, enter your Toyota account, database password and optional MQTT
   (`mqtt_host: core-mosquitto` for the Mosquitto app).
5. Start the app and click **Open Web UI**. Enable **Show in sidebar** for a permanent entry.

The app uses a Home Assistant variant of the same multi-arch image and reads `/data/options.json`;
environment variables still win from the app options. The web UI runs through **Home Assistant ingress**,
so no host port is exposed by default and `dashboard_password` can stay empty. The optional `8080/tcp` port is off by default; set a
dashboard password before enabling it. Backups use `backup: cold` for a consistent database. See
[HOME_ASSISTANT.md](HOME_ASSISTANT.md) and [`toyota_dashboard/DOCS.md`](../toyota_dashboard/DOCS.md)
for all options and topics.

## 4.5 Reverse proxy and TLS

The container listens on **8080** over HTTP. Terminate TLS in Caddy, Traefik, nginx or HA ingress.
The app trusts `X-Forwarded-For` and `X-Forwarded-Proto`. For a path-prefixed proxy it also reads
`X-Forwarded-Prefix` (and Home Assistant's legacy `X-Ingress-Path`), so Blazor links, redirects and
SignalR stay under the prefix. HSTS, CSP `upgrade-insecure-requests` and the `Secure` flag on UI
preference cookies are enabled only when the request uses HTTPS (directly or via `X-Forwarded-Proto`);
plain HTTP on port 8080 works without extra configuration.

## 4.6 First start

1. Check `docker compose logs` for `Application started` and `Now listening on`.
2. Open `/healthz`; it should return `200` (and `degraded` without Toyota credentials).
3. Go to **Settings** and save your Toyota account, or use the environment variables.
4. Wait for the first sync (a few seconds) or press **Refresh now**.
5. Then configure **EV energy**: profile per car, capacity, price, AC/DC efficiency.
6. Optional: configure MQTT for Home Assistant.

# 5. First configuration

## 5.1 Toyota account

You can configure the account in two ways:

1. **Settings → Toyota account** in the UI (recommended): e-mail and password are stored encrypted in
   the database, with an extra AES-256-GCM layer on top of the database encryption.
2. **Environment variables** in `.env`: `TOYOTA_USERNAME` and `TOYOTA_PASSWORD`.

The precedence is:

```text
Settings (database)  >  environment  >  add-on options  >  appsettings.json
```

The dashboard never logs passwords, tokens or the database key. A stored password is never shown
again; "Remove stored account" lets the env/config values apply again.

## 5.2 Database and master key

The SharpCoreDB database (`/data/toyotaclient.scdb`) is encrypted with AES-256-GCM. The master key
comes from, in order:

1. `SHARPCOREDB_PASSWORD` (strongest: key outside the data volume).
2. The add-on option `database_password`.
3. `/data/master.key` (owner-only, generated or remembered).
4. Otherwise the app starts **locked** and asks for the password on `/unlock`; `/api/*` returns `423`.

Without `SHARPCOREDB_PASSWORD`, a new installation automatically generates a key in `master.key`.
That works, but the key then sits next to the database. For production: set a long random password
and delete `master.key`.

> **Backup tip:** store `SHARPCOREDB_PASSWORD` in your password manager. Without that password (or
> `master.key`) the database is permanently unreadable.

## 5.3 EV settings

Go to **Settings → EV energy**. These values drive every kWh, loss and cost calculation.

| Setting | Default | Meaning |
|---------|---------|---------|
| EV profile per car | Automatic (model/year detection) | Fills capacity, reference and AC/DC; choose the exact trim |
| Usable battery capacity | 64.0 kWh (bZ4X profile) | Net kWh; the basis of every calculation |
| Electricity price | € 0.30/kWh | For session and €/100 km cost |
| AC efficiency | 88% | Estimate when there is no charger meter |
| DC efficiency | 95% | Estimate when there is no charger meter |

Choose an **EV profile** such as **bZ4X 2022 Launch Edition · 20" · glass roof** for the early
1-phase car at 19.4 kWh/100 km, or a **2025+ 73.1 kWh · 22 kW** profile for the facelift. The profile
is stored per VIN as `energy.profile.<VIN>`; **Automatic** clears that choice and uses the model name
and year. The capacity field fills with the profile value and remains manually overridable. See
[2.3](#23-ev-profiles-bz4x-bz4x-touring-c-hr) for the complete preset list.

The profile also supplies the reference consumption (18.3 kWh/100 km for the standard bZ4X), maximum
AC (11 kW) and DC (150 kW) for the comparison and the charging-curve explanation. A per-vehicle
override always wins.

> **Why manual?** Toyota does not expose usable net capacity or kWh counters through the API. Without
> the right capacity, kWh, loss and cost are systematically wrong. A 10% capacity error produces a
> 10% error in every kWh calculation.

## 5.4 MQTT and Home Assistant

Enter your broker in **Settings → Home Assistant MQTT**:

| Field | Example |
|-------|---------|
| Host | `core-mosquitto` (HA add-on) or `192.168.1.10` |
| Port | `1883` |
| Username/password | your MQTT credentials |
| Discovery prefix | `homeassistant` |
| State topic prefix | `toyota` |

The publisher reconnects within about 15 seconds; no restart is required. Without a broker, the rest
of the dashboard keeps working.

## 5.5 Remote commands (optional and risky)

`ENABLE_REMOTE_COMMANDS=true` adds lock, climate and `charge_now` actions to the UI, API and MQTT.
This is **off** by default. The UI always asks for explicit confirmation and every action is audited in
`sync_runs`. Use it only when you understand the physical consequences.

# 6. Using the dashboard

## 6.1 Overview (`/`)

One card per vehicle with:

- SOC ring, electric range, odometer and time to full.
- Charging status, climate status, lock state and open doors/windows.
- Location with a link to OpenStreetMap.
- 30-day EV metrics: consumption, energy charged, charging loss and energy cost.
- **Refresh** (gateway cache) and optional **Lock/Unlock/Climate** with confirmation.

A **Stale** badge appears when the newest snapshot is older than 30 minutes. The dashboard then keeps
showing the last known values.

## 6.2 Energy (`/energy`)

This page is the heart of the EV dashboard.

1. **Choose vehicle and period** (30 days, 90 days, 1 year) and optionally press **Recompute now**.
2. **Summary**: distance, kWh/100 km, energy charged, metered kWh, charging loss, cost and estimated
   full range.
3. **Profile comparison**: your consumption next to the selected reference, with the difference in
   percent.
4. **Charging time**: for an open session, an estimate to 80% and 100%.
5. **Where the energy went**: driving, climate, standby and charging loss, each in kWh and percent.
6. **AC vs DC**: sessions, battery kWh, metered kWh, loss, peak power and how many sessions were
   measured.
7. **Daily chart**: driving versus charging per day (last 60 days with data).
8. **Per month**: distance, consumption, energy charged, loss, cost and €/100 km.
9. **Charging sessions**: start/end SOC, duration, battery kWh, metered kWh with source badge, loss,
   power, cost and an input field for a manual meter reading. **Curve** opens the charging curve.
10. **By temperature / By average speed**: consumption in buckets.
11. **Battery condition**: estimated full range and a monthly trend with sample count.

> **Charging-curve caveat:** the car reports SOC in 1% steps. An AC curve is therefore coarse; the DC
> taper of a bZ4X is clearly visible because several percent are added per interval.

## 6.3 Trips (`/trips`)

- Filter by vehicle and date range.
- Table with distance, duration, average/maximum speed, energy (kWh) and kWh/100 km.
- **Map** on a trip: GPS track over OpenStreetMap with start/end markers.
- **Download CSV** with `energy_kwh` and `kwh_per_100km`.
- Shareable link to a trip (`/trips?trip=…&from=…&to=…`).
- **Similar trips** (SharpCoreDB vector engine): every trip is stored as a 13-dimension vector built from
  numbers the car already reports — distance, duration, average and maximum speed, consumption, SOC
  drop, hour of day, weekday, start position and driving bearing. The HNSW index ranks earlier trips by
  resemblance, so you see the trip that most looks like this one (weather, wind, pace) instead of a
  route average. No AI model and no API key: everything stays inside the encrypted `.scdb` file.
  Rebuild with `POST /api/vehicles/{vin}/trips/vectors/refresh`, read with
  `GET /api/vehicles/{vin}/trips/{tripId}/similar?limit=5`. Details and the engine issues we reported are
  in [SharpCoreDB in this project](SHARPCOREDB.md).

## 6.4 Statistics (`/statistics`)

- Range trend from daily snapshots.
- Weekly totals (distance and driving time).
- Service reminder based on the odometer trend and `SERVICE_INTERVAL_KM`.
- Recurring routes: trips with the same start and end points (within 500 m), compared by distance,
  duration and kWh/100 km.

## 6.4b Route planner (`/planner`)

- Pick the car, enter origin and destination coordinates (or take the car's last position) and set the
  departure time, start SOC, reserve and whether climate runs.
- The page calculates with **your own measured consumption** per speed and temperature bucket, with
  the forecast temperature and wind at the moment you pass each point, and with the elevation profile
  of the route. Headwind weighs heavier than tailwind; descending only gives part of it back.
- Result: distance, energy, consumption, arrival SOC, the verdict against the reserve, the charging
  stops with their power (AC/DC) and time from **your own measured charging curve**, a per-leg table
  (speed, headwind) and the SOC curve with the reserve line next to the route on the map.
- When the trip does not fit on one charge, the planner searches DC chargers along the route
  (OpenStreetMap, keyless; optionally Open Charge Map with `OPENCHARGEMAP_API_KEY`), at least
  `PLANNING_MIN_DC_KW` and within `PLANNING_CORRIDOR_KM` of the route. The same calculation is
  available as `POST /api/vehicles/{vin}/plan` and `GET /api/planning/providers`.
- Without enough measured trips the planner uses the profile reference and says so in a warning;
  without a weather forecast or elevation profile the rest still works and the page reports what is
  missing.
- The model can calibrate itself: **Settings → Route model** fits rolling resistance, drag area,
  auxiliary and heating power on your own trips (the weather of older trips is fetched historically
  and stored). While a plausible model exists, plans are labelled `calibrated` and you see the error on
  held-out trips; one click removes it again.

## 6.5 Settings (`/settings`)

- **Toyota account**: save/remove, effective source and masked user.
- **Home Assistant MQTT**: broker, prefixes and connection status.
- **EV energy**: profile and capacity per car, price, AC/DC efficiency.
- **Runtime**: data directory, database path, master-key origin, sync interval, retention and command
  state.
- **Recent sync runs**: audit of the last fifteen cycles.
- **Integration endpoints**: overview of the available API routes.

## 6.6 Login and unlock

- With `DASHBOARD_PASSWORD`, the UI asks for a password (cookie, 12-hour sliding expiry).
- Without a password, the dashboard is open on a trusted network; the UI says so explicitly.
- When the database exists but no master key is available, `/unlock` opens. Only `/unlock`, `/login`,
  `/healthz`, `/auth/*` and static assets work then; the API returns `423 Locked`.

## 6.7 Appearance, themes and languages

The dashboard uses a responsive cockpit layout: a sticky sidebar on desktop, an off-canvas drawer on
mobile, and cards, metrics, tables and buttons that remain usable at every screen size.

### Themes

The top-right selector offers **System**, **Dark**, **Light** and **High contrast**. The choice is
stored per browser and applied server-side, so the page does not flash the wrong theme. **System**
follows the operating-system preference. High contrast uses black, white and yellow with stronger
borders and focus rings for WCAG readability.

### Languages

The language selector sits next to the theme selector. Without an explicit choice the dashboard uses
the browser language when supported; otherwise it falls back to English. A chosen language is stored
in a cookie and wins on later visits. The available languages are **English, Dutch, German, French and
Spanish**. Dates, numbers and the HTML language are included.

### Screenshots

| Dark | Light | High contrast |
|:---:|:---:|:---:|
| ![Dark dashboard](screenshots/dashboard-dark.png) | ![Light dashboard](screenshots/dashboard-light.png) | ![High contrast](screenshots/dashboard-contrast.png) |

The screenshots use a real vehicle in the English UI; VIN and location links are redacted.

# 7. The energy model

## 7.1 What Toyota does and does not provide

The electric payload includes:

- `batteryLevel` (SOC in %)
- `evRange` and `evRangeWithAc` (range)
- `chargingStatus` (for example `CHARGING`, `NOT_CHARGING`, `CHARGE_COMPLETE`)
- `remainingChargeTime`
- `chargingSchedules` and `nextChargingEvent`

The trips endpoint provides length, duration, speeds and a `fuelConsumption` field. The latter is
**fuel**, not electric energy; it is usually empty for EVs. There is therefore **no kWh counter** and
no charging-session object.

The dashboard solves that with an explicit model:

```text
battery energy (kWh) = ΔSOC% / 100 × usable battery capacity (kWh)
```

That is why capacity in Settings is so important. Every kWh, loss, cost and range trend depends on it.

## 7.2 Detecting charging sessions

A session is a contiguous series of snapshots with an active charging status.

- **Start**: first snapshot with `CHARGING`.
- **End**: first non-charging snapshot (`NOT_CHARGING`, `CHARGE_COMPLETE`, `PLUGGED_IN`, …).
- **Gap**: more than six hours without snapshots closes the session as *incomplete*, and a later
  charging snapshot starts a new session.
- **SOC**: the first and last point *with* SOC inside the session. This prevents losing a session when
  Toyota's first `CHARGING` snapshot has no SOC yet.
- **Duration**: from first to last snapshot, at least one minute.
- **Average power**: battery kWh divided by duration.
- **Peak power**: highest power between two consecutive snapshots (at most two hours apart).
- **AC/DC**: a session with an average or peak of ≥ 30 kW is classified as DC; otherwise AC. This is a
  heuristic, not a charger readout.
- **Open session**: while the car charges, `EndedUtc` is empty and the UI shows a **live** badge.

Sessions are rebuilt from snapshots on every analysis. A manual meter reading lives in a separate
override table and survives that rebuild.

## 7.3 Charging loss: measured or estimated

**Battery energy** is the SOC increase × capacity. **Metered energy** is what came out of the charger.
The difference is charging loss:

```text
loss (kWh)     = metered − battery
efficiency (%) = battery / metered × 100
loss (%)       = loss / metered × 100
```

Three sources, in this order:

1. **Manual override** per session (UI or API). Takes precedence.
2. **Wallbox counter** via MQTT or API: a cumulative kWh counter. The dashboard takes the last reading
   before the session start and the first reading after the session end. A counter reset or a gap of
   more than 36 hours is rejected.
3. **Estimate** with the AC/DC efficiency from Settings. The session then gets the `estimated` badge.

> **Honesty first.** An estimated loss is not a measurement. Without a wallbox counter, `estimated` is
> the best estimate, but it can differ by a few percentage points. The UI, API and JSON dump therefore
> always state the source.

## 7.4 Worked example (bZ4X)

Assumptions: 64 kWh usable, 30% to 70%, 2 hours 35 minutes, wallbox 28.4 kWh, € 0.30/kWh.

```text
battery    = (70 - 30) / 100 × 64      = 25.6 kWh
metered    = 28.4 kWh (measured)
loss       = 28.4 - 25.6               = 2.8 kWh
efficiency = 25.6 / 28.4 × 100         = 90.1%
loss %     = 2.8 / 28.4 × 100          = 9.9%
cost       = 28.4 × 0.30               = € 8.52
avg power  = 25.6 / (155/60)           = 9.9 kW (AC)
```

At 19.4 kWh/100 km (Launch Edition reference), 25.6 kWh corresponds to about **132 km** of range.
The cost per 100 km is then about **€ 5.82**. This is exactly the kind of figure the car app does not
show.

## 7.5 Energy per trip

For every trip, the dashboard looks for:

- the last snapshot **before** the start (at most 6 hours old);
- the first snapshot **after** the end (at most 8 hours later).

The SOC difference × capacity is the trip energy. It is accepted only when the implied consumption is
between **3 and 60 kWh/100 km**. Otherwise the SOC step is too coarse (short trip) or the data too old,
and the dashboard falls back to distance × the profile reference (18.3 standard, 19.4 Launch Edition).
That row gets the `estimate` method.

> **1% resolution.** The car reports SOC in whole percent. On a short trip, one percent is already
> 0.64 kWh; the method is then less accurate. Longer trips and multiple snapshots improve it.

## 7.6 The energy budget

The budget splits energy across four categories:

| Category | Source |
|----------|--------|
| **Driving** | Sum of trip energy |
| **Climate** | SOC drop while parked and climate active |
| **Standby** | SOC drop while parked without climate (vampire drain) |
| **Charging loss** | Measured or estimated losses from charging sessions |

An interval counts only when:

- SOC exists on both sides;
- the time between snapshots is positive and at most 12 hours;
- the car is not charging;
- the odometer moved no more than 0.3 km.

This prevents double-counting driving kilometres and keeps climate and standby visible. It is one of
the biggest differences from a route planner: those do not show vampire drain or preconditioning.

## 7.7 Temperature and speed buckets

- **Temperature**: per trip, the nearest ambient temperature within 6 hours is used. Buckets:
  `< 0 °C`, `0–10 °C`, `10–20 °C`, `20–30 °C`, `≥ 30 °C`.
- **Speed**: based on average speed: `< 30`, `30–50`, `50–80`, `80–110`, `≥ 110 km/h`.

Without an ambient-temperature input, the temperature table stays empty; that is normal. Publish a
weather sensor on `toyota/<vin>/input/ambient_temperature` to fill it, or pick a provider in
**Settings → Outside temperature**. Available are **Open-Meteo** (default) and **MET Norway** — free,
worldwide and keyless — **KNMI** with the Dutch 10-minute station network, **Bright Sky (DWD)**, which
covers Germany only, and **OpenWeatherMap**. KNMI and OpenWeatherMap need a free key; it is stored
encrypted per provider in the database. The choice in the UI wins from `WEATHER_PROVIDER` and applies
within five minutes without a restart. The newest reading also appears in Home Assistant as the
**Outside temperature** sensor (`toyota/<vin>/sensor/ambient_temperature`).

The app then reads the air temperature itself at the car's last position, rounded to two decimals
(~1 km); with a fixed latitude and longitude you pin your home and the car's location never leaves the
server. It asks at most once per `WEATHER_CACHE_MINUTES` (default 30) per car, and while a reading
already exists inside that window — from your own sensor, for example — the weather service is not
used. A failure is logged and retried on the next round.

## 7.8 Battery condition and trend

The estimated full range is:

```text
estimated range at 100% = reported range / (SOC / 100)
```

The dashboard takes the median of the last 45 days, using only samples between 20% and 95% SOC and
results between 100 and 1000 km. That filters extreme estimates at 100% or nearly empty.

The **monthly trend** groups the same samples by month and shows only months with at least three
samples. A slow decline over months is a signal; one cold week is not. This is an estimate based on
range and SOC, **not a BMS State-of-Health measurement**.

## 7.9 EV profile, charging curve and 80% ETA

The selected EV profile supplies:

- 64 kWh usable / 71.4 kWh gross for the standard bZ4X (or 54/57.7, 69/73.1, 71/74.7 or 72/77 kWh
  for the facelift, Touring and C-HR+);
- 18.3 kWh/100 km reference for the standard bZ4X, 19.4 for the 2022 Launch Edition with 20-inch
  wheels and glass roof;
- 6.6 kW 1-phase or 11/22 kW 3-phase AC and 150 kW DC.

The Energy page compares your period consumption with the reference and shows the difference in
percent. The **charging curve** calculates battery power per interval and plots it against SOC. On a
bZ4X DC session you see the taper above roughly 60–70%; on AC the line is flatter and coarser.

For an open session, the dashboard estimates the remaining time:

```text
minutes to target = (target% - current%) / 100 × capacity / average power × 60
```

The 80% estimate is often more useful for DC practice than Toyota's 100% estimate. It is an
approximation based on the average power so far; the taper can extend the remaining time.

# 8. Measuring charging loss in practice

## 8.1 Without a charger meter

Without a wallbox counter or manual reading, the dashboard uses the AC/DC efficiency from Settings:

- **AC** default 88% → about 12% loss.
- **DC** default 95% → about 5% loss.

The session gets the **estimated** badge. That is an assumption, not a measurement. The values are
deliberately realistic, but can differ per charger, cable, temperature and SOC range.

## 8.2 Wallbox counter via MQTT (recommended)

Feed the dashboard a **cumulative** kWh counter from your charger. This can be a Home Assistant
sensor, an EVSE integration or a Modbus reading.

Topic:

```text
toyota/<vin>/input/charger_energy
```

Payload: one number in kWh, for example `12453.7`.

Home Assistant automation:

```yaml
automation:
  - alias: Toyota - feed wallbox counter
    trigger:
      - platform: time_pattern
        minutes: "/5"
    action:
      - service: mqtt.publish
        data:
          topic: toyota/VIN/input/charger_energy
          payload: "{{ states('sensor.wallbox_total_energy') }}"
```

Requirements:

- The sensor must be **cumulative** (total kWh), not the consumption of the current session.
- The value must be in **kWh**, not Wh.
- Update at least every 5–15 minutes, so there is a reading before and after the session.
- On a counter reset or a gap of more than 36 hours, the dashboard ignores that delta and falls back
  to the estimate.

The dashboard takes the last reading **before** the session start and the first reading **after** the
end. The difference is the metered energy. This also works when you connect the car later or
disconnect it earlier.

## 8.3 Manual meter reading per session

On `/energy`, every session has a **Meter (kWh)** input field. Enter the value your charger or energy
meter reported for that session, or leave it empty to use the estimate again.

Via the API:

```bash
curl -X POST http://localhost:8080/api/vehicles/<VIN>/charging/<SESSION_ID>/meter \
  -H "Content-Type: application/json" \
  -d '{"meterKwh": 28.4}'
```

The session then gets the **manual** badge and the loss is actually calculated. The override survives
a recalculation of the sessions.

## 8.4 What is normal?

| Situation | Typical loss | Note |
|-----------|--------------|------|
| AC at home, 11 kW | 8–15% | Charger, cable, on-board charger, BMS, standby |
| AC 1-phase, 3.7 kW | 10–18% | Fixed overhead weighs relatively heavily |
| DC fast charging | 3–10% | Cooling and charging strategy; taper above 60–70% |
| Cold pack | Higher | Pre-heating costs energy; charging loss rises |
| Very high SOC | Higher | Balancing and finishing cost time/energy |

A negative loss is impossible; the dashboard clamps at zero. A suspiciously high loss often points to
a wrong meter (Wh instead of kWh), a non-cumulative sensor or a wrong battery capacity.

## 8.5 Checklist for reliable charging loss

- [ ] Usable capacity is correct for your car/trim.
- [ ] Wallbox sensor is cumulative and in kWh.
- [ ] The sensor updates more often than the average session duration.
- [ ] No counter reset during the measurement period.
- [ ] AC and DC sessions are not mixed up.
- [ ] For a fair comparison, use the same source (meter/manual/estimate).

# 9. Home Assistant and MQTT

## 9.1 Connecting

Enter your broker in **Settings → Home Assistant MQTT** (recommended) or through environment
variables:

```env
HOMEASSISTANT__MQTT__HOST=core-mosquitto
HOMEASSISTANT__MQTT__PORT=1883
HOMEASSISTANT__MQTT__USERNAME=mqtt
HOMEASSISTANT__MQTT__PASSWORD=your-broker-password
HOMEASSISTANT__MQTT__DISCOVERY_PREFIX=homeassistant
HOMEASSISTANT__MQTT__BASE_TOPIC=toyota
```

After connecting, the entities appear within seconds under **Settings → Devices & services → MQTT**.
The publisher reconnects automatically and subscribes to the input topics again after a reconnect.

## 9.2 Entities

| Entity | Type | Unit/class |
|--------|------|------------|
| Battery level | sensor | `%`, battery |
| Electric range | sensor | `km`, distance |
| Odometer | sensor | `km`, distance, total_increasing |
| Charging status | sensor | raw Toyota status |
| Minutes to full | sensor | `min`, duration |
| Charging power | sensor | `kW`, power (only during an open session) |
| Climate target | sensor | `°C`, temperature |
| Outside temperature | sensor | `°C`, temperature (weather provider or MQTT input) |
| Location name | sensor | reverse-geocoded name |
| Consumption | sensor | `kWh/100 km` (30 days) |
| Charging loss | sensor | `%` (30 days) |
| Energy cost | sensor | `€/100 km` (30 days) |
| Energy charged / driven / standby / climate | sensor | `kWh`, energy |
| Last charge energy / loss | sensor | `kWh` / `%` |
| Estimated full range | sensor | `km`, distance |
| Locked | binary_sensor | lock |
| Climate running | binary_sensor | power |
| Charging | binary_sensor | battery_charging |
| Door open / window open | binary_sensor | door / window |
| Location | device_tracker | GPS (`lat,lon`) |
| Doors (lock) | lock | only with remote commands |
| Climate control | switch | only with remote commands |
| Refresh | button | only with remote commands |

The derived energy sensors cover the **last 30 days**. The full JSON dump contains the same summary
plus the calculation timestamp.

## 9.3 Topics and the JSON dump

| Topic | Direction | Retained | Payload |
|-------|-----------|----------|---------|
| `homeassistant/<component>/toyota_<vin>/<object>/config` | → | yes | discovery |
| `toyota/bridge/availability` | → | yes | `online` / `offline` |
| `toyota/<vin>/sensor/<object>` | → | yes | value |
| `toyota/<vin>/binary_sensor/<object>` | → | yes | `ON` / `OFF` |
| `toyota/<vin>/device_tracker/location` | → | yes | `lat,lon` |
| `toyota/<vin>/lock/state` | → | yes | `LOCKED` / `UNLOCKED` |
| `toyota/<vin>/lock/set` | ← | no | `LOCK` / `UNLOCK` |
| `toyota/<vin>/switch/climate/set` | ← | no | `ON` / `OFF` |
| `toyota/<vin>/state` | → | yes | full JSON dump |
| `toyota/<vin>/input/charger_energy` | ← | no | cumulative kWh |
| `toyota/<vin>/input/ambient_temperature` | ← | no | °C |
| `toyota/<vin>/input/electricity_price` | ← | no | €/kWh |

The JSON dump is intended for templates and Node-RED. Short form:

```json
{
  "schema": 1,
  "vin": "VIN",
  "name": "My bZ4X",
  "capturedUtc": "2026-12-27T15:00:00+00:00",
  "batteryLevel": 62,
  "evRangeKm": 271,
  "odometerKm": 18432.1,
  "chargingStatus": "NOT_CHARGING",
  "locked": true,
  "energy": {
    "sessionCount": 6,
    "chargedKwh": 184.2,
    "meteredKwh": 202.8,
    "lossKwh": 18.6,
    "lossPercent": 9.2,
    "drivingKwh": 161.7,
    "kWhPer100Km": 17.9,
    "cost": 60.84,
    "costPer100Km": 6.73,
    "estimatedFullRangeKm": 436,
    "computedUtc": "2026-12-27T15:00:02+00:00"
  }
}
```

## 9.4 Input topics

Three topics feed the analysis:

| Topic | Payload | Effect |
|-------|---------|--------|
| `toyota/<vin>/input/charger_energy` | cumulative kWh | Measured charging loss per session |
| `toyota/<vin>/input/ambient_temperature` | °C | Temperature buckets on the Energy page |
| `toyota/<vin>/input/electricity_price` | €/kWh | Updates the price used for cost |

Example automation:

```yaml
automation:
  - alias: Toyota - feed wallbox and temperature
    trigger:
      - platform: time_pattern
        minutes: "/5"
    action:
      - service: mqtt.publish
        data:
          topic: toyota/VIN/input/charger_energy
          payload: "{{ states('sensor.wallbox_total_energy') | float(0) }}"
      - service: mqtt.publish
        data:
          topic: toyota/VIN/input/ambient_temperature
          payload: "{{ states('sensor.outdoor_temperature') | float(0) }}"
```

Replace `VIN` with your car's VIN, exactly as used in the state topics.

## 9.5 Example automations

**Notification when charging is complete:**

```yaml
automation:
  - alias: Toyota - charge complete
    trigger:
      - platform: state
        entity_id: binary_sensor.my_bz4x_charging
        from: "on"
        to: "off"
        for: "00:02:00"
    action:
      - service: notify.mobile_app_phone
        data:
          title: "bZ4X"
          message: >-
            Charging complete at {{ states('sensor.my_bz4x_battery_level') }}%.
            Last session: {{ states('sensor.my_bz4x_last_charge_kwh') }} kWh,
            loss {{ states('sensor.my_bz4x_last_charge_loss_pct') }}%.
```

**Warning for high charging loss:**

```yaml
automation:
  - alias: Toyota - high charging loss
    trigger:
      - platform: numeric_state
        entity_id: sensor.my_bz4x_last_charge_loss_pct
        above: 15
        for: "00:05:00"
    action:
      - service: notify.mobile_app_phone
        data:
          message: "Charging loss above 15%. Check the wallbox meter or battery capacity."
```

**Pre-heat on weekdays:**

```yaml
automation:
  - alias: Toyota - preheat before commute
    trigger:
      - platform: time
        at: "07:15:00"
    condition:
      - condition: time
        weekday: [mon, tue, wed, thu, fri]
      - condition: numeric_state
        entity_id: sensor.my_bz4x_battery_level
        above: 30
    action:
      - service: switch.turn_on
        target:
          entity_id: switch.my_bz4x_climate_control
```

**80% reminder during DC charging:**

```yaml
automation:
  - alias: Toyota - 80 percent reached
    trigger:
      - platform: numeric_state
        entity_id: sensor.my_bz4x_battery_level
        above: 79
    condition:
      - condition: state
        entity_id: binary_sensor.my_bz4x_charging
        state: "on"
    action:
      - service: notify.mobile_app_phone
        data:
          message: "bZ4X is above 80%. Stop fast charging if that was your plan."
```

## 9.6 MQTT troubleshooting

| Symptom | Check |
|---------|-------|
| No device | `docker logs` for `MQTT connected`; `mosquitto_sub -t 'homeassistant/#' -v` |
| Entities unavailable | Container stopped or broker gone; availability is `offline` |
| No lock/switch | `ENABLE_REMOTE_COMMANDS=true` and whether the car supports it |
| Meter readings not arriving | Topic exactly `toyota/<VIN>/input/charger_energy`; payload numeric in kWh |
| Loss stays estimated | No reading before/after the session, or wrong topic; check the session source |
| Duplicate devices | Two containers with the same client ID; give each instance a unique ID |

# 10. JSON API

## 10.1 Authentication and errors

- `/healthz` is always anonymous.
- Without `DASHBOARD_PASSWORD`, the API is open on your trusted network.
- With `DASHBOARD_PASSWORD`, the same cookie session and authorisation as the UI apply.
- A locked database returns `423 Locked` with a short JSON message.
- Errors have the form `{"error":"code","message":"..."}`.
- Rate limiting: manual refresh is 60 seconds per vehicle; Toyota limits remain respected.

## 10.2 Endpoints

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/healthz` | liveness, `status`, master-key origin |
| GET | `/api/vehicles` | stored vehicles |
| GET | `/api/vehicles/{vin}/latest` | newest snapshot |
| GET | `/api/vehicles/{vin}/trips?from=&to=&limit=` | trips with energy |
| GET | `/api/vehicles/{vin}/trips.csv?from=&to=` | CSV export |
| GET | `/api/vehicles/{vin}/energy?days=30` | energy report |
| GET | `/api/vehicles/{vin}/charging/sessions?days=90&limit=` | charging sessions |
| GET | `/api/vehicles/{vin}/charging/{sessionId}/curve` | charging curve |
| POST | `/api/vehicles/{vin}/charging/{sessionId}/meter` | manual meter reading |
| POST | `/api/vehicles/{vin}/energy/charger` | cumulative charger meter |
| POST | `/api/vehicles/{vin}/energy/ambient` | ambient temperature |
| POST | `/api/vehicles/{vin}/refresh?wake=true` | manual refresh |
| POST | `/api/vehicles/{vin}/commands` | remote command (opt-in) |

Dates are `YYYY-MM-DD`; `from` and `to` are inclusive. `days` is a period in days (1–365).

## 10.3 Examples

**Vehicles and latest status:**

```bash
curl -s http://localhost:8080/api/vehicles | jq
curl -s http://localhost:8080/api/vehicles/VIN/latest | jq
```

**Trips with energy:**

```bash
curl -s "http://localhost:8080/api/vehicles/VIN/trips?from=2026-12-01&to=2026-12-27&limit=50" | jq
curl -s "http://localhost:8080/api/vehicles/VIN/trips.csv?from=2026-12-01&to=2026-12-27" -o trips.csv
```

**Energy report:**

```bash
curl -s "http://localhost:8080/api/vehicles/VIN/energy?days=30" | jq '.summary, .budget'
```

Short response:

```json
{
  "summary": {
    "sessionCount": 6,
    "chargedKwh": 184.2,
    "meteredKwh": 202.8,
    "lossKwh": 18.6,
    "lossPercent": 9.2,
    "drivingKwh": 161.7,
    "distanceKm": 903.4,
    "kwhPer100Km": 17.9,
    "cost": 60.84,
    "costPer100Km": 6.73,
    "lastSessionKwh": 25.6,
    "lastSessionLossPercent": 9.9,
    "lastSessionPowerKw": 9.9,
    "estimatedFullRangeKm": 436,
    "lastSessionIsOpen": false
  },
  "budget": {
    "drivingKwh": 161.7,
    "climateKwh": 4.8,
    "standbyKwh": 9.1,
    "chargingLossKwh": 18.6,
    "totalKwh": 194.2
  }
}
```

**Sessions and curve:**

```bash
curl -s "http://localhost:8080/api/vehicles/VIN/charging/sessions?days=90&limit=20" | jq
curl -s "http://localhost:8080/api/vehicles/VIN/charging/SESSION_ID/curve" | jq '.count, .points[0:3]'
```

**Meter readings and temperature:**

```bash
curl -X POST http://localhost:8080/api/vehicles/VIN/charging/SESSION_ID/meter \
  -H "Content-Type: application/json" -d '{"meterKwh": 28.4}'

curl -X POST http://localhost:8080/api/vehicles/VIN/energy/charger \
  -H "Content-Type: application/json" -d '{"kwh": 12453.7, "source": "charger"}'

curl -X POST http://localhost:8080/api/vehicles/VIN/energy/ambient \
  -H "Content-Type: application/json" -d '{"tempC": 7.5}'
```

**Refresh and commands:**

```bash
curl -X POST "http://localhost:8080/api/vehicles/VIN/refresh?wake=false"
curl -X POST http://localhost:8080/api/vehicles/VIN/commands \
  -H "Content-Type: application/json" -d '{"command":"lock"}'
```

Remote commands return `403` when `ENABLE_REMOTE_COMMANDS` is off and `502` on a Toyota error.

# 11. Configuration reference

## 11.1 Environment variables

| Variable | Default | Meaning |
|----------|---------|---------|
| `TOYOTA_USERNAME` | — | MyToyota e-mail |
| `TOYOTA_PASSWORD` | — | MyToyota password |
| `TOYOTA_API_KEY` | public OneApp key | Override if Toyota rotates it |
| `TOYOTA_TIMEOUT_SECONDS` | `60` | HTTP timeout |
| `DASHBOARD_DATA_DIR` | `/data` | Database, token cache and master.key |
| `SHARPCOREDB_PASSWORD` | unset | Master key; strongest option |
| `DASHBOARD_PASSWORD` | unset | UI/API login |
| `ENABLE_REMOTE_COMMANDS` | `false` | Lock/climate/charge_now |
| `SYNC_INTERVAL_MINUTES` | `5` | Poll interval |
| `TRIP_LOOKBACK_DAYS` | `30` | Trip import window |
| `SNAPSHOT_RETENTION_DAYS` | `365` | Snapshot retention |
| `SERVICE_INTERVAL_KM` | `15000` | Service reminder |
| `EV_BATTERY_CAPACITY_KWH` | `64` | Fallback capacity |
| `ELECTRICITY_PRICE_PER_KWH` | `0.30` | Price per kWh |
| `EV_AC_EFFICIENCY` | `88` | AC efficiency (%) |
| `EV_DC_EFFICIENCY` | `95` | DC efficiency (%) |
| `ENERGY_LOOKBACK_DAYS` | `90` | Analysis window (max. 120) |
| `MAP_TILES` | `true` | OSM tiles under the route map |
| `HOMEASSISTANT__MQTT__HOST` | unset | Broker host; empty = off |
| `HOMEASSISTANT__MQTT__PORT` | `1883` | Broker port |
| `HOMEASSISTANT__MQTT__USERNAME` | unset | Broker user |
| `HOMEASSISTANT__MQTT__PASSWORD` | unset | Broker password |
| `HOMEASSISTANT__MQTT__DISCOVERY_PREFIX` | `homeassistant` | Discovery prefix |
| `HOMEASSISTANT__MQTT__BASE_TOPIC` | `toyota` | State prefix |
| `TZ` | system | Local-time display |
| `ASPNETCORE_HTTP_PORTS` | `8080` | Listen port in the container |

Development only: `TOYOTA_CREDENTIALS_DIR` points to a directory with
`ToyotaClientUsername.txt` and `ToyotaClientPassword.txt`; in Production this is ignored.

## 11.2 Add-on options

| Option | Type | Default |
|--------|------|---------|
| `toyota_username` / `toyota_password` | str/password | empty |
| `database_password` | password | empty |
| `dashboard_password` | password | empty |
| `enable_remote_commands` | bool | `false` |
| `sync_interval_minutes` | int 1–1440 | `5` |
| `trip_lookback_days` | int 1–120 | `30` |
| `snapshot_retention_days` | int 7–3650 | `365` |
| `service_interval_km` | int | `15000` |
| `ev_battery_capacity_kwh` | float 5–250 | `64` |
| `electricity_price_per_kwh` | float 0–10 | `0.30` |
| `ev_ac_efficiency` | float 50–100 | `88` |
| `ev_dc_efficiency` | float 50–100 | `95` |
| `energy_lookback_days` | int 7–120 | `90` |
| `mqtt_host` | str | empty |
| `mqtt_port` | port | `1883` |
| `mqtt_username` / `mqtt_password` | str/password | empty |
| `mqtt_discovery_prefix` | str | `homeassistant` |

The app version is `1.7.0`; it serves the UI through Home Assistant ingress. Use
`mqtt_host: core-mosquitto` for the Mosquitto app. The optional `8080/tcp` port is off by default;
set `dashboard_password` before enabling direct access.

## 11.3 Precedence

```text
Settings in the database
    > environment variables
        > add-on options (/data/options.json)
            > appsettings.json
```

The UI shows the effective source under **Toyota account**. A stored account overrides the env
values; "Remove stored account" disables them again.

## 11.4 Retention and storage

| Data | Retention |
|------|-----------|
| Snapshots | `SNAPSHOT_RETENTION_DAYS` (365) |
| Sync runs | 30 days |
| Sessions, meter readings, temperatures | follow snapshot retention |
| Trips | unlimited (small) |
| Overrides | kept |

At 5-minute polling, about 288 snapshots per day are produced. Increase the interval to 10–15 minutes
to save Toyota limits or disk space; charging sessions and trips keep working, only the resolution
gets coarser.

## 11.5 Recommended tuning

| Situation | Advice |
|-----------|--------|
| Raspberry Pi / NAS | `SYNC_INTERVAL_MINUTES=10`, retention 365 |
| Energy analysis only | `ENERGY_LOOKBACK_DAYS=90`, `MAP_TILES=false` |
| Heavy user / many trips | retention 730, but watch DB size |
| Toyota rate limit | interval 10–15 min; no `wake` in the background |
| Two cars | one account, both VINs; separate capacity per car |
| Frequently changing price | publish `electricity_price` via MQTT |

# 12. Management, backup and upgrades

## 12.1 Logs and health

```bash
docker compose logs -f --tail=200
curl -s http://localhost:8080/healthz | jq
```

`/healthz` reports, among other things:

- `status`: `healthy`, `degraded` or `locked`;
- the master-key origin (`Environment`, `Configuration`, `KeyFile`, `GeneratedKeyFile`, `Missing`);
- whether the database is reachable.

The container health check uses the same route through `dotnet … --healthcheck`; there is no curl in
the image.

## 12.2 Backup and restore

Stop the container so the database file is consistent:

```bash
docker compose stop
rm -rf toyota-data-backup && mkdir toyota-data-backup
docker cp toyota-dashboard:/data/. toyota-data-backup/
docker compose start
```

Restore:

```bash
docker compose stop
docker cp toyota-data-backup/. toyota-dashboard:/data/
docker compose start
```

The database is AES-256-GCM encrypted. Without `SHARPCOREDB_PASSWORD` or `master.key`, a backup
cannot be opened. Store the key separately from the backup.

## 12.3 Upgrading

```bash
docker compose pull
docker compose up -d
```

The schema is applied idempotently at startup. New tables appear automatically; existing snapshots
and trips are preserved. Always make a backup before a large jump.

The published image has tags:

- `latest` — newest `master`;
- `1.7.0` — version;
- `sha-<commit>` — reproducible.

For production, prefer a version tag or digest over `latest`.

## 12.4 Resource usage and database size

- Image: about 398 MB.
- RAM: 150–400 MB in normal use, depending on Blazor sessions.
- Database: mostly snapshots. 5-minute polling ≈ 288 rows per day; 365 days ≈ 105k rows.
- Increase the interval or lower retention if disk space is a problem.
- Do not run two containers on the same `/data` directory; SharpCoreDB is single-writer.

## 12.5 Resetting

For a full reset, remove the stack and its named data volume. This is irreversible:

```bash
docker compose down -v   # note: database + master.key are gone
docker compose up -d
```

# 13. Security and privacy

## 13.1 Database and secrets

- SharpCoreDB file: AES-256-GCM.
- Toyota and MQTT passwords: extra AES-256-GCM layer with PBKDF2-SHA256 (210,000 iterations,
  per-install salt), on top of the database encryption.
- Passwords are never logged, never shown again and never returned by the API.
- The master key comes from env, add-on option, `master.key` or the unlock screen.
- Without a key the app starts **locked**; the API answers `423`.

## 13.2 Web security

- SafeWebCore Blazor/WebSocket preset: CSP with nonce, HSTS, frame-ancestors, A+ headers.
- No third-party assets except optional OpenStreetMap tiles.
- `MAP_TILES=false` removes the CSP exception and the external tile requests.
- No inline styles; the gauge and charts use SVG/progress elements.
- Optional cookie login with constant-time comparison and 12-hour sliding expiry.
- Remote commands are opt-in and require confirmation.

## 13.3 What leaves the container?

| Destination | When | Data |
|-------------|------|------|
| Toyota | every sync | account, VIN, status |
| MQTT broker | on publish | status, energy, location in the JSON dump |
| OpenStreetMap | when you open a route and `MAP_TILES=true` | tile requests with the raw map area |
| Weather/charger | only when you publish it | temperature/kWh via MQTT |

There is no analytics, telemetry or cloud service from the authors. The JSON dump contains location
and energy; only use an MQTT broker you trust.

## 13.4 Toyota API and 12V battery

- The dashboard reads the gateway cache by default; it does not wake the car for every poll.
- Only a manual refresh with `wake=true` requests a real wake.
- Polling too aggressively can cause Toyota rate limits or 12V drain. Use 5–15 minutes.
- Remote commands can physically operate the car; use them deliberately.

## 13.5 Reporting vulnerabilities

Report security issues privately via
<https://github.com/MPCoreDeveloper/SharpToyotaClient/security/advisories/new>, not in a public issue.
See [SECURITY.md](../SECURITY.md).

# 14. Troubleshooting

## 14.1 Symptoms and solutions

| Symptom | Likely cause | Solution |
|---------|--------------|----------|
| Toyota login fails | wrong password, MFA, region | check the MyToyota website; use an EU account; inspect logs |
| No vehicles | account without a car or API error | `/api/vehicles`, logs for 401/403 |
| Everything stays empty | first sync not finished | wait or press **Refresh now** |
| `Stale` badge | car asleep or stale gateway cache | manual refresh; do not force a 12V wake |
| Database locked | no master key | `SHARPCOREDB_PASSWORD` or `/unlock` |
| Wrong master password | different key than at creation | use the original key; the database cannot be opened without it |
| API `423` | database locked | unlock in the UI |
| API `401` | login required | sign in or remove `DASHBOARD_PASSWORD` |
| Refresh `429` | throttle | wait 60 seconds |
| No MQTT device | broker/credentials/discovery | logs for `MQTT connected`; `mosquitto_sub` |
| No charging sessions | no active `CHARGING` snapshot | check sync interval and Toyota status |
| Loss stays `estimated` | no meter reading before/after session | wallbox counter or manual value |
| No temperature buckets | no ambient input | publish `input/ambient_temperature` |
| No charging curve | too few snapshots/SOC steps | check after a longer session; DC works better |
| Container unhealthy | app not starting or DB/port | `docker logs`, `/healthz`, data directory permissions |
| Port unreachable | host port taken/firewall | choose another host port, check firewall |
| High CPU/memory | too-short sync, large DB, many tabs | raise interval, lower retention, restart container |
| Remote command `403` | commands off | `ENABLE_REMOTE_COMMANDS=true` |
| HA add-on no UI | ingress/port | Open Web UI; check add-on log |

## 14.2 Useful commands

```bash
docker compose ps
docker compose logs -f --tail=200
docker exec -it toyota-dashboard dotnet SharpToyotaClient.Dashboard.dll --healthcheck
curl -s http://localhost:8080/healthz | jq
curl -s http://localhost:8080/api/vehicles | jq
mosquitto_sub -h <broker> -t 'homeassistant/#' -v
mosquitto_sub -h <broker> -t 'toyota/<vin>/state' -v
```

## 14.3 Common misconceptions

- **"The loss is 0%"** — there is no meter and the estimate is (almost) equal to battery energy;
  check the source badge.
- **"My consumption is 12 kWh/100 km"** — check the capacity; a too-low capacity produces too-low kWh
  and therefore too-low consumption.
- **"The curve is empty"** — SOC changes in whole percent; a short AC session has too few positive
  intervals.
- **"The car is offline"** — Toyota's gateway cache can be stale; the dashboard shows that as stale,
  not as an error.

# 15. Development and tests

## 15.1 Requirements

- .NET SDK **11.0.101** (see `global.json`)
- C# 15
- Node is not needed for the dashboard UI
- Python 3 with `markdown`, `pypdf` and `fpdf2` for the PDF manual
- Chrome or Edge for PDF generation

## 15.2 Building and testing

```bash
dotnet build SharpToyotaClient.slnx
dotnet test tests/SharpToyotaClient.Dashboard.Tests
dotnet test tests/SharpToyotaClient.Tests --filter "FullyQualifiedName~OfflineUnitTests"
```

The dashboard suite contains 119 offline tests (EV engine, repositories, MQTT payloads, page
rendering, security). The client suite has 10 offline unit tests; integration tests require Toyota
credentials.

## 15.3 Running locally

```powershell
.\scripts\run-dashboard-dev.ps1
```

Or manually:

```powershell
$env:SHARPCOREDB_PASSWORD = "local-dev-password"
$env:DASHBOARD_DATA_DIR   = "$env:TEMP\toyota-dash-data"
dotnet run --project src/SharpToyotaClient.Dashboard
```

Without Toyota credentials the app still starts; `/healthz` is `degraded` and the sync fails with a
clear message.

## 15.4 Project structure

```text
src/
  SharpToyotaClient/                 # Toyota client library
  SharpToyotaClient.Dashboard/       # Blazor + SharpCoreDB + MQTT
    Components/Pages/                # Home, Energy, Trips, Statistics, Settings
    Data/                            # records, schema, repositories, EV profiles
    Services/                        # sync, EV engine, analytics, HA
    Endpoints/                       # JSON API and health
  SharpToyotaClient.Demo.Console.App/
tests/
  SharpToyotaClient.Tests/
  SharpToyotaClient.Dashboard.Tests/
docs/
  MANUAL.md                          # Dutch manual source
  MANUAL-EN.md                       # English manual source
  manual.css                         # print stylesheet
  *.md                               # detailed documentation
scripts/
  build-manual.py                    # Markdown -> HTML -> PDF
  build-manual.ps1
```

## 15.5 Regenerating the manual

Dutch PDF (default):

```powershell
python scripts/build-manual.py
# or:
.\scripts\build-manual.ps1
```

English PDF:

```powershell
python scripts/build-manual.py --language en
```

The script reads the version from the dashboard csproj, writes `docs/manual.html` (or
`docs/manual-en.html`), prints to PDF with Chrome/Edge, stamps page numbers and writes
`docs/SharpToyotaDashboard-Manual-<version>.pdf` or
`docs/SharpToyotaDashboard-Manual-EN-<version>.pdf`.

Options:

```bash
python scripts/build-manual.py --output docs/manual-preview.pdf --no-stamp
python scripts/build-manual.py --language en --output docs/manual-en-preview.pdf --no-stamp
python scripts/build-manual.py --browser "C:\Program Files\Google\Chrome\Application\chrome.exe"
```

## 15.6 Publishing the container

The workflow `.github/workflows/container.yml` builds and pushes on a push to `master`:

- platforms `linux/amd64` and `linux/arm64`;
- tags `latest`, version and `sha-<commit>`;
- the GHCR package is made public;
- buildx cache through GitHub Actions.

Locally:

```bash
docker build -t ghcr.io/mpcoredeveloper/sharp-toyota-dashboard:dev .
docker run --rm -p 8080:8080 -e SHARPCOREDB_PASSWORD=test ghcr.io/mpcoredeveloper/sharp-toyota-dashboard:dev
```

## 15.7 Conventions

- Async all the way, `CancellationToken` on all I/O.
- Nullable reference types enabled.
- XML docs on public types/methods.
- Pure calculations in `EvEnergy`; no database/network in that class.
- New derived data belongs in a repository and must be idempotently reconstructable.
- New MQTT payloads and pages get offline tests.

# 16. FAQ and glossary

## 16.1 Frequently asked questions

**Does this work with a Toyota EV other than the bZ4X?**
Yes, as long as the MyToyota API provides usable EV status. The dashboard uses a generic model; the
EV profile only fills defaults (choose the correct trim or set the usable capacity per car).

**Does it work with a hybrid or petrol car?**
Technically the client can fetch data, but the dashboard is EV-first: fuel fields are not shown or
exported. Without SOC/charging data the energy views stay empty.

**Does it plan routes like ABRP?**
No. It measures and analyses your actual use, charging loss, charging curve and battery condition. It
is a dashboard, not a route planner.

**How accurate is it?**
The biggest uncertainties are battery capacity and 1% SOC resolution. With a correct capacity and a
wallbox counter, charging loss is well measurable; without a meter it is an estimate.

**Does it send data to the cloud?**
Only to Toyota (for the API), your own MQTT broker and optionally OpenStreetMap for map tiles. There
is no analytics or telemetry service from the authors.

**Does it increase 12V drain?**
The dashboard reads the gateway cache by default and does not wake the car for every poll. Only a
manual refresh with `wake=true` requests a real wake. Polling too frequently is unwise anyway.

**Why is my charging loss 0 or estimated?**
Without a wallbox counter or manual meter reading there is no measured energy. The badge shows the
source. See chapter 8.

**Can I track multiple cars?**
Yes, on one Toyota account. Each vehicle gets its own snapshots, sessions, profile and MQTT device.

**Does it work as a Home Assistant app?**
Yes, as an add-on and as a standalone Docker container with MQTT discovery.

**Can I use it without MQTT?**
Yes. The web app and API work fully; only the HA integration and input topics are unavailable.

**How do I export data?**
Trips as CSV through the button or `/api/vehicles/{vin}/trips.csv`. The full JSON state is on MQTT.

**How do I delete everything?**
Stop the container and remove the data directory. That erases database, key and history. Make a
backup first.

**Do I need to update the container every time?**
No. `docker compose pull && docker compose up -d` is enough; the workflow publishes new images.

**Why is fuel consumption not in the CSV?**
Because the dashboard is EV-first. The CSV contains `energy_kwh` and `kwh_per_100km`.

## 16.2 Glossary

| Term | Meaning |
|------|---------|
| **SOC** | State of Charge: battery percentage |
| **Usable / gross** | Net kWh you can use vs. total pack capacity |
| **kWh/100 km** | Energy consumption, the EV counterpart of l/100 km |
| **AC / DC** | Alternating current (home/wallbox) vs. direct current (fast charging) |
| **Charging loss** | Energy delivered by the charger that does not reach the battery |
| **Meter reading** | Cumulative kWh counter of the charger |
| **Vampire drain / standby** | Energy loss while the car is parked |
| **Preconditioning** | Preparing climate/battery before departure or fast charging |
| **Taper** | Reduction of charging power at higher SOC |
| **MQTT** | Lightweight messaging protocol for HA and IoT |
| **Retained** | Broker keeps the last message for new subscribers |
| **Discovery** | HA creates entities automatically from a config topic |
| **JSON dump** | Complete state of one car on one topic |
| **Snapshot** | One status measurement at a point in time |
| **Session** | Continuous charging period |
| **Bucket** | Grouped temperature or speed class |
| **Master key** | Password that decrypts the database |
| **Retention** | How long history is kept |
| **WLTP / reference** | Standardised consumption as a comparison point |
| **BMS / SoH** | Battery Management System / State of Health; the dashboard only estimates indirectly |

# Appendix A — First-installation checklist

- [ ] Docker/Compose present; correct architecture (amd64/arm64).
- [ ] `.env` with Toyota account and a strong `SHARPCOREDB_PASSWORD`.
- [ ] `docker compose up -d` and `/healthz` = 200.
- [ ] First sync returns a vehicle and a snapshot.
- [ ] **Settings → EV energy**: profile, capacity, price, AC/DC efficiency.
- [ ] Optional: MQTT configured and the HA device appeared.
- [ ] Optional: wallbox counter on `input/charger_energy`.
- [ ] Optional: ambient temperature on `input/ambient_temperature`.
- [ ] Backup of the `toyota-data` volume and the master key made.
- [ ] Remote commands enabled only if you really need them.

# Appendix B — MQTT quick reference

```text
State:     toyota/<vin>/sensor/<object>
Binary:    toyota/<vin>/binary_sensor/<object>
Location:  toyota/<vin>/device_tracker/location
Lock:      toyota/<vin>/lock/state  /  set
Climate:   toyota/<vin>/switch/climate/state  /  set
Refresh:   toyota/<vin>/button/refresh/set
Dump:      toyota/<vin>/state
Inputs:    toyota/<vin>/input/charger_energy
           toyota/<vin>/input/ambient_temperature
           toyota/<vin>/input/electricity_price
Bridge:    toyota/bridge/availability
```

# Appendix C — API quick reference

```text
GET  /healthz
GET  /api/vehicles
GET  /api/vehicles/{vin}/latest
GET  /api/vehicles/{vin}/trips?from=&to=&limit=
GET  /api/vehicles/{vin}/trips.csv?from=&to=
GET  /api/vehicles/{vin}/energy?days=30
GET  /api/vehicles/{vin}/charging/sessions?days=90&limit=
GET  /api/vehicles/{vin}/charging/{sessionId}/curve
POST /api/vehicles/{vin}/charging/{sessionId}/meter     {"meterKwh": 28.4}
POST /api/vehicles/{vin}/energy/charger                 {"kwh": 12453.7, "source": "charger"}
POST /api/vehicles/{vin}/energy/ambient                 {"tempC": 7.5}
POST /api/vehicles/{vin}/refresh?wake=true
POST /api/vehicles/{vin}/commands                       {"command": "lock"}
```

# Appendix D — Links and disclaimer

- Repository: <https://github.com/MPCoreDeveloper/SharpToyotaClient>
- Container: <https://github.com/MPCoreDeveloper/SharpToyotaClient/pkgs/container/sharp-toyota-dashboard>
- Issues: <https://github.com/MPCoreDeveloper/SharpToyotaClient/issues>
- Security: <https://github.com/MPCoreDeveloper/SharpToyotaClient/security/advisories/new>
- Home Assistant: <https://www.home-assistant.io/>
- OpenStreetMap: <https://www.openstreetmap.org/copyright>

This is an independent community project and is not affiliated with, approved by or supported by
Toyota Motor Corporation. All product names and trademarks are the property of their respective
owners. Use at your own risk and within the terms of Toyota Connected Services.
















