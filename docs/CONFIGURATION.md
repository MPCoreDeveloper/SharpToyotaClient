# Configuration reference

All runtime configuration for `SharpToyotaClient.Dashboard`. Values come from (highest priority first):

```text
Settings saved in the encrypted database
    > environment variables
        > Home Assistant app options (/data/options.json)
            > appsettings.json
```

Toyota credentials saved in **Settings** override the environment. Removing them falls back to the
environment/app values.

## Environment variables

| Variable | Default | Description |
|----------|---------|-------------|
| `TOYOTA_USERNAME` | — | MyToyota account e-mail |
| `TOYOTA_PASSWORD` | — | MyToyota password |
| `TOYOTA_API_KEY` | public OneApp key | Override if Toyota rotates the public key |
| `TOYOTA_TIMEOUT_SECONDS` | `60` | Toyota HTTP timeout |
| `DASHBOARD_DATA_DIR` | `/data` | Database, token cache, `master.key` |
| `SHARPCOREDB_PASSWORD` | unset | Database master password (strongest option) |
| `DASHBOARD_PASSWORD` | unset | Cookie login for UI + API; unset = open on trusted network |
| `ENABLE_REMOTE_COMMANDS` | `false` | Lock/unlock, climate, `charge_now` |
| `SYNC_INTERVAL_MINUTES` | `5` | Background poll interval |
| `TRIP_LOOKBACK_DAYS` | `30` | Trip import window |
| `SNAPSHOT_RETENTION_DAYS` | `365` | Snapshot/energy retention |
| `SERVICE_INTERVAL_KM` | `15000` | Service reminder interval |
| `EV_BATTERY_CAPACITY_KWH` | `64` | Fallback usable battery capacity |
| `ELECTRICITY_PRICE_PER_KWH` | `0.30` | Price for session/per-100-km cost |
| `EV_AC_EFFICIENCY` | `88` | AC efficiency (%) when no meter reading exists |
| `EV_DC_EFFICIENCY` | `95` | DC efficiency (%) when no meter reading exists |
| `ENERGY_LOOKBACK_DAYS` | `90` | Snapshot window for session detection (capped at 120) |
| `WEATHER_PROVIDER` | `off` | Outside-temperature provider: `off`, `open-meteo`, `knmi`, `brightsky`, `met-no` or `openweathermap` |
| `WEATHER_CACHE_MINUTES` | `30` | Minimum minutes between two lookups per vehicle (5–1440) |
| `WEATHER_LATITUDE` | unset | Fixed latitude instead of the car's live position |
| `WEATHER_LONGITUDE` | unset | Fixed longitude instead of the car's live position |
| `WEATHER_BASE_URL` | Open-Meteo | Endpoint override for Open-Meteo (self-hosted or a proxy) |
| `MAP_TILES` | `true` | OpenStreetMap tiles under trip routes |
| `HOMEASSISTANT__MQTT__HOST` | unset | Broker host; empty disables MQTT |
| `HOMEASSISTANT__MQTT__PORT` | `1883` | Broker port |
| `HOMEASSISTANT__MQTT__USERNAME` | unset | Broker username |
| `HOMEASSISTANT__MQTT__PASSWORD` | unset | Broker password |
| `HOMEASSISTANT__MQTT__DISCOVERY_PREFIX` | `homeassistant` | Home Assistant discovery prefix |
| `HOMEASSISTANT__MQTT__BASE_TOPIC` | `toyota` | State/dump topic prefix |
| `TZ` | host | Local time display |
| `ASPNETCORE_HTTP_PORTS` | `8080` | Container listen port |
| `TOYOTA_CREDENTIALS_DIR` | unset | Development-only credential folder |

## Home Assistant app options

```yaml
toyota_username: ""
toyota_password: ""
database_password: ""
dashboard_password: ""
enable_remote_commands: false
sync_interval_minutes: 5
trip_lookback_days: 30
snapshot_retention_days: 365
service_interval_km: 15000
ev_battery_capacity_kwh: 64
electricity_price_per_kwh: 0.30
ev_ac_efficiency: 88
ev_dc_efficiency: 95
energy_lookback_days: 90
weather_provider: "off"
weather_cache_minutes: 30
mqtt_host: ""
mqtt_port: 1883
mqtt_username: ""
mqtt_password: ""
mqtt_discovery_prefix: homeassistant
```

The app reads `/data/options.json` directly; no s6-overlay or bashio is involved. In a Home Assistant
app the UI is served through ingress and the optional `8080/tcp` host port is off by default. Leave
`dashboard_password` empty with ingress; set it before enabling direct access. The app declares
`services: mqtt:want` and uses `mqtt_host: core-mosquitto` for the Mosquitto app.

## Settings in the dashboard

| Page | Values |
|------|--------|
| Toyota account | e-mail/password (encrypted with an extra AES-GCM layer) |
| Home Assistant MQTT | host, port, user, password, discovery prefix, base topic |
| EV energy | EV profile **per vehicle**, usable capacity, price, AC/DC efficiency |
| Runtime | read-only: paths, key origin, intervals, retention, command state |

The selected profile is stored as `energy.profile.<VIN>`; an empty or unknown key falls back to model
and model-year detection (a 2025+ bZ4X defaults to the 73.1 kWh/11 kW facelift). Per-vehicle capacity
is stored as `energy.capacity_kwh.<VIN>`; a global default lives under
`energy.capacity_kwh.default`. Price and efficiency use `energy.price_per_kwh`,
`energy.ac_efficiency_pct` and `energy.dc_efficiency_pct`.

### EV profile presets

| Key | Vehicle | Usable / gross | AC | DC |
|-----|---------|----------------|----|----|
| `bz4x` | bZ4X 2022–2024 (auto) | 64.0 / 71.4 | 11 kW, 3-phase | 150 kW |
| `bz4x-2022-1phase` | bZ4X 2022–2024 launch | 64.0 / 71.4 | 6.6 kW, 1-phase | 150 kW |
| `bz4x-2022-launch-edition` | bZ4X 2022 Launch Edition, 20", glass roof | 64.0 / 71.4 | 6.6 kW, 1-phase | 150 kW |
| `bz4x-2022-launch-edition-3phase` | bZ4X 2022 Launch Edition, 20", glass roof | 64.0 / 71.4 | 11 kW, 3-phase | 150 kW |
| `bz4x-2022-awd` | bZ4X 2022–2024 AWD | 64.0 / 71.4 | 11 kW, 3-phase | 150 kW |
| `bz4x-2025-577` | bZ4X 2025+ 57.7 kWh | 54.0 / 57.7 | 11 kW, 3-phase | 150 kW |
| `bz4x-2025-731-11` | bZ4X 2025+ 73.1 kWh | 69.0 / 73.1 | 11 kW, 3-phase | 150 kW |
| `bz4x-2025-731-22` | bZ4X 2025+ 73.1 kWh | 69.0 / 73.1 | 22 kW, 3-phase | 150 kW |
| `bz4x-2025-awd-22` | bZ4X 2025+ AWD 73.1 kWh | 69.0 / 73.1 | 22 kW, 3-phase | 150 kW |
| `bz4x-touring` | bZ4X Touring 2026 (auto) | 71.0 / 74.7 | 11 kW, 3-phase | 150 kW |
| `bz4x-touring-awd-22` | bZ4X Touring 2026 AWD | 71.0 / 74.7 | 22 kW, 3-phase | 150 kW |
| `chrplus` | C-HR+ (auto) | 54.0 / 57.7 | 11 kW, 3-phase | 150 kW |
| `chrplus-577` | C-HR+ 57.7 kWh | 54.0 / 57.7 | 11 kW, 3-phase | 150 kW |
| `chrplus-77-11` | C-HR+ 77 kWh | 72.0 / 77.0 | 11 kW, 3-phase | 150 kW |
| `chrplus-77-22` | C-HR+ 77 kWh | 72.0 / 77.0 | 22 kW, 3-phase | 150 kW |
| `chrplus-77-awd-22` | C-HR+ AWD 77 kWh | 72.0 / 77.0 | 22 kW, 3-phase | 150 kW |

The reference consumption is 18.3 kWh/100 km for the base bZ4X, 19.4 for the Launch Edition with
20-inch wheels and glass roof, and 16.6–18.7 for the C-HR+ range. The dashboard only auto-detects the
model; choose the phase/battery preset that matches the car. A per-vehicle capacity override still
wins from the preset.

## Ambient temperature

Toyota's API does not expose an outside temperature, so the temperature buckets on `/energy` stay
empty unless something supplies a reading. Two kinds of source exist:

| Source | How it arrives | Notes |
|--------|----------------|-------|
| Your own sensor | MQTT `toyota/<vin>/input/ambient_temperature` or `POST /api/vehicles/{vin}/energy/ambient` | Always wins while it is recent |
| Weather provider | **Settings → Ambient temperature** (or `WEATHER_PROVIDER`) | Five providers, see below |

| Provider | Key | Coverage | API key |
|----------|-----|----------|---------|
| Open-Meteo | `open-meteo` (default) | Worldwide | none |
| KNMI | `knmi` | Netherlands (10-minute stations) | free API key |
| Bright Sky (DWD) | `brightsky` | Germany (interpolated from DWD stations) | none |
| MET Norway | `met-no` | Worldwide | none (sends the User-Agent their terms require) |
| OpenWeatherMap | `openweathermap` | Worldwide | free key, stored encrypted |

Keys are stored per provider under `weather.apikey.<provider>`, so switching between KNMI and
OpenWeatherMap keeps both keys without re-entering them.

Pick the provider in the UI; the selection is stored in `app_settings` and therefore **wins from the
environment variables**. `WEATHER_PROVIDER` remains the default for a fresh install, and a change in
the UI takes effect within five minutes without a restart (the probe re-reads the settings on every
tick). Bright Sky only has German DWD sources, so a car parked outside Germany gets a clear
"no source near this position" warning instead of a silent failure — pick Open-Meteo or MET Norway
for worldwide coverage. KNMI uses the Dutch 10-minute station network through its EDR API and asks
for a free API key (raw `Authorization` header, no `Bearer`); OpenWeatherMap uses a query parameter.
Both keys live in the encrypted secret store, never in plain settings, and the probe pauses with a
warning while the selected provider has no key.

The probe only runs for **electric** vehicles, asks at most once per `WEATHER_CACHE_MINUTES` per
vehicle, and skips the request entirely when an ambient reading already exists inside that window.
That single rule both protects the free tiers and makes your own sensor authoritative: publish a
temperature and the probe stays quiet.

Whatever stores the reading — your sensor, `POST /api/vehicles/{vin}/energy/ambient` or the probe —
the newest value is also published to Home Assistant as the `Outside temperature` sensor
(`toyota/<vin>/sensor/ambient_temperature`, `°C`, `temperature`) and as `ambientTemperatureC` plus
`ambientTemperatureUtc` in the JSON dump on `toyota/<vin>/state`.

Position: the probe uses the vehicle's last known coordinates, rounded to **two decimals** (~1 km)
before they leave the host, because the models are coarser than that anyway. Set a fixed
latitude/longitude in Settings (or `WEATHER_LATITUDE`/`WEATHER_LONGITUDE`) to use your home and never
send the car's location at all. Coordinates of `0,0` — what some APIs report when there is no fix —
are ignored.

```bash
WEATHER_PROVIDER=open-meteo
WEATHER_CACHE_MINUTES=30
WEATHER_LATITUDE=52.09
WEATHER_LONGITUDE=5.12
```

Failures are logged as a warning and retried on the next tick; a weather outage never blocks a sync
or the UI. An unknown provider name is reported once instead of being silently ignored.

## Storage and retention

| Data | Retention |
|------|-----------|
| Snapshots | `SNAPSHOT_RETENTION_DAYS` (365) |
| Sync runs | 30 days |
| Charging sessions, meter readings, ambient temperatures | same as snapshot retention |
| Trips and routes | forever (small) |
| Session meter overrides | kept |

At a 5-minute interval one vehicle produces ~288 snapshots/day (~105k/year). Increase the interval or
lower retention on small disks. The single-file SharpCoreDB layout has no physical indexes, so every
repository query is bounded per vehicle with a `LIMIT`; see
[docs/DASHBOARD.md](DASHBOARD.md#why-every-query-is-bounded).

## Tuning

| Situation | Recommendation |
|-----------|----------------|
| Raspberry Pi / NAS | `SYNC_INTERVAL_MINUTES=10`, retention 365 |
| Energy analysis only | `ENERGY_LOOKBACK_DAYS=90`, `MAP_TILES=false` |
| Toyota rate limits | 10–15 minute interval; never wake in background |
| Two cars | one account; set capacity per VIN |
| Dynamic tariff | publish `toyota/<vin>/input/electricity_price` |
| Public exposure | set `DASHBOARD_PASSWORD`, terminate TLS in a reverse proxy |

## Precedence examples

- Saved Toyota credentials in Settings win from `TOYOTA_USERNAME`/`TOYOTA_PASSWORD`.
- A selected EV profile wins from model detection; a per-vehicle capacity wins from both the profile and
  `EV_BATTERY_CAPACITY_KWH`.
- An MQTT electricity price updates `energy.price_per_kwh` in the database and wins from the env value.
- Environment variables always win from app options, which win from `appsettings.json`.

## Docker compose example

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
    security_opt:
      - no-new-privileges:true

volumes:
  toyota-data:
```

The named volume is initialized with the image's non-root `app` ownership. When you prefer a host
directory, give it to UID/GID `1654:1654` before starting the container.

See [DOCKER.md](DOCKER.md) for backup, upgrades and reverse proxy notes, and
[HOME_ASSISTANT.md](HOME_ASSISTANT.md) for the entity/topic reference.
