# Sharp Toyota Dashboard — Home Assistant app documentation

This app runs the same application as the Docker Compose deployment, published as a Home Assistant
variant of the multi-architecture container. Home
Assistant starts it on the internal app network and opens the Blazor UI through **ingress**, so there
is no host port to expose and no second login when `dashboard_password` is left empty.

## Install

1. Open **Settings → Apps → Install app** (older Home Assistant: **Settings → Add-ons → Add-on store**).
2. Open the ⋮ menu → **Repositories**.
3. Add `https://github.com/MPCoreDeveloper/SharpToyotaClient`.
4. Install **Sharp Toyota Dashboard**.
5. Open the **Configuration** tab and set at least `toyota_username`, `toyota_password` and a strong
   `database_password`.
6. Start the app and select **Open Web UI**. Use **Show in sidebar** if you want a permanent Toyota
   entry.

The app version in `config.yaml` is also the image tag. Version `1.7.0` pulls
`ghcr.io/mpcoredeveloper/sharp-toyota-dashboard-addon:1.7.0` (linux/amd64 and linux/arm64) from GHCR.
This variant uses the same application as the main image, but its entrypoint repairs the Supervisor's
root-owned `/data` bind mount and then drops to the non-root `app` user.

## Home Assistant ingress

`ingress: true` and `ingress_port: 8080` are enabled. Home Assistant authenticates the user and
forwards requests below `/api/hassio_ingress/<token>/`; the app reads `X-Forwarded-Prefix` (and the
older `X-Ingress-Path` header) and keeps Blazor links, redirects and the SignalR connection below
that prefix.

Because ingress already authenticates the user, leave `dashboard_password` empty. If you enable the
optional `8080/tcp` port for direct access, set `dashboard_password` as well; that port is outside
Home Assistant ingress and has its own login.

The `watchdog` checks `/healthz` every few minutes and restarts the app if the web process stops
answering.

## Options

| Option | Default | Purpose |
|--------|---------|---------|
| `toyota_username` | empty | MyToyota / Toyota Connected Services Europe e-mail |
| `toyota_password` | empty | MyToyota password |
| `database_password` | empty | Encrypts `/data/toyotaclient.scdb`; keep a backup |
| `dashboard_password` | empty | Optional extra UI/API password; leave empty with ingress |
| `enable_remote_commands` | `false` | Adds lock/unlock, climate and refresh controls |
| `sync_interval_minutes` | `5` | Toyota polling interval (1–1440) |
| `trip_lookback_days` | `30` | Trip import window (1–120) |
| `snapshot_retention_days` | `365` | Snapshot/energy retention (7–3650) |
| `service_interval_km` | `15000` | Service reminder interval |
| `ev_battery_capacity_kwh` | `64` | Fallback usable capacity; override per vehicle in Settings |
| `electricity_price_per_kwh` | `0.30` | Cost estimates |
| `ev_ac_efficiency` | `88` | AC grid-to-battery efficiency without a meter |
| `ev_dc_efficiency` | `95` | DC charger-to-battery efficiency |
| `energy_lookback_days` | `90` | Charging-session detection window (7–120) |
| `weather_provider` | `off` | Outside temperature: `off`, `open-meteo`, `knmi`, `brightsky`, `met-no`, `openweathermap` |
| `weather_latitude` / `weather_longitude` | unset | Fixed position instead of the car's; API keys (KNMI, OpenWeatherMap) are entered in the UI |
| `weather_cache_minutes` | `30` | Minimum minutes between two lookups per vehicle (5–1440) |
| `mqtt_host` | empty | `core-mosquitto` for the Mosquitto app, or another broker host |
| `mqtt_port` | `1883` | Broker port; `8883` for TLS |
| `mqtt_username` | empty | Broker username |
| `mqtt_password` | empty | Broker password |
| `mqtt_discovery_prefix` | `homeassistant` | Discovery prefix |

The app declares `services: mqtt:want`, so the Supervisor makes the Mosquitto service available when
it is installed. Enter `core-mosquitto` as `mqtt_host` and the MQTT credentials you created for Home
Assistant. MQTT remains disabled while `mqtt_host` is empty.

## Vehicle profiles

Toyota's API does not report the trim, wheels, roof or on-board charger, so pick the exact car per VIN
in **Settings → EV energy**. `Automatic` matches the model name and model year; the usable-capacity
field always wins from the preset, so a calibrated value is possible.

| Preset | Car | Usable / gross kWh | AC | DC |
|---|---|---|---|---|
| `bz4x` *(auto)* | bZ4X 2022–2024 | 64.0 / 71.4 | 11 kW, 3-phase | 150 kW |
| `bz4x-2022-1phase` | bZ4X 2022–2024, early cars | 64.0 / 71.4 | 6.6 kW, 1-phase | 150 kW |
| `bz4x-2022-launch-edition` | 2022 Launch Edition, 20", glass roof | 64.0 / 71.4 | 6.6 kW, 1-phase | 150 kW |
| `bz4x-2022-launch-edition-3phase` | same trim with 3-phase charger | 64.0 / 71.4 | 11 kW, 3-phase | 150 kW |
| `bz4x-2022-awd` | bZ4X 2022–2024 AWD | 64.0 / 71.4 | 11 kW, 3-phase | 150 kW |
| `bz4x-2025-577` | bZ4X 2025+ 57.7 kWh | 54.0 / 57.7 | 11 kW, 3-phase | 150 kW |
| `bz4x-2025-731-11` | bZ4X 2025+ 73.1 kWh | 69.0 / 73.1 | 11 kW, 3-phase | 150 kW |
| `bz4x-2025-731-22` | bZ4X 2025+ 73.1 kWh, high grade | 69.0 / 73.1 | 22 kW, 3-phase | 150 kW |
| `bz4x-2025-awd-22` | bZ4X 2025+ AWD 73.1 kWh | 69.0 / 73.1 | 22 kW, 3-phase | 150 kW |
| `bz4x-touring` *(auto)* | bZ4X Touring 2026 | 71.0 / 74.7 | 11 kW, 3-phase | 150 kW |
| `bz4x-touring-awd-22` | bZ4X Touring 2026 AWD | 71.0 / 74.7 | 22 kW, 3-phase | 150 kW |
| `chrplus` *(auto)* | C-HR+ 2026 | 54.0 / 57.7 | 11 kW, 3-phase | 150 kW |
| `chrplus-577` | C-HR+ 57.7 kWh | 54.0 / 57.7 | 11 kW, 3-phase | 150 kW |
| `chrplus-77-11` | C-HR+ 77 kWh | 72.0 / 77.0 | 11 kW, 3-phase | 150 kW |
| `chrplus-77-22` | C-HR+ 77 kWh, high grade | 72.0 / 77.0 | 22 kW, 3-phase | 150 kW |
| `chrplus-77-awd-22` | C-HR+ AWD 77 kWh | 72.0 / 77.0 | 22 kW, 3-phase | 150 kW |

Two clarifications:

- **There is no 64 kWh gross bZ4X.** 64 kWh is the usable part of the 71.4 kWh pack; a 64 kWh gross
  preset would corrupt every kWh, charging-loss and cost figure.
- **Toyota ships no 2-phase charger.** It is 6.6 kW single-phase or 11/22 kW three-phase; using two
  phases of a three-phase supply is a wallbox choice, not a car profile.

The interface ships **system / dark / light / high-contrast** themes and is translated into
**English, Dutch, German, French and Spanish**. The browser language is used by default; a manual
choice is remembered in a cookie.

## Data and backups

The encrypted database, token cache, generated `master.key` and `options.json` live in `/data`.
`backup: cold` stops the app during a Home Assistant backup so the single-file SharpCoreDB database
is copied consistently. Back up the add-on regularly and keep `database_password` (or `master.key`)
separate from the backup.

If the database already exists without a usable key, the UI asks for the master password on
`/unlock`. Setting `database_password` to the same value avoids that screen.

## MQTT entities

With MQTT configured, Home Assistant creates a device per vehicle with battery, range, charging,
energy, cost, charging-loss, full-range and outside-temperature sensors, binary sensors and a device
tracker. See
[the full Home Assistant guide](https://github.com/MPCoreDeveloper/SharpToyotaClient/blob/master/docs/HOME_ASSISTANT.md)
for entity names, topics, the retained JSON dump on `toyota/<vin>/state` and input topics for wallbox
energy, ambient temperature and dynamic price.

## Troubleshooting

- **The page is blank behind ingress**: make sure the app version is `1.7.0` or newer. Older
  images do not understand the ingress prefix.
- **401/403 from Toyota**: check the account in **Settings** or the add-on options; Toyota may require
  a fresh login after a password change.
- **MQTT entities do not appear**: verify `mqtt_host`, the Mosquitto app is running, and the MQTT
  integration is configured in Home Assistant. The app log reports `MQTT connected`.
- **The app restarts repeatedly**: open the app **Log** tab. A wrong `database_password` for an
  existing database is the usual cause; correct it or remove the database after making a backup.
- **No direct URL works**: that is expected. Use **Open Web UI** (ingress), or enable the optional
  `8080/tcp` port and set `dashboard_password`.

## Security notes

- A short root entrypoint makes the bind-mounted `/data` writable, then drops to the non-root `app`
  user. The application process runs unprivileged and writes only to `/data`.
- Ingress is the recommended access path; the optional host port is disabled by default.
- Remote vehicle commands are off unless `enable_remote_commands` is explicitly enabled.
- The project is an independent community project and is not affiliated with Toyota.

## License

MIT. See the [repository license](https://github.com/MPCoreDeveloper/SharpToyotaClient/blob/master/LICENSE).
