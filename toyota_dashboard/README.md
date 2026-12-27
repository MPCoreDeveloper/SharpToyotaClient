# Sharp Toyota Dashboard — Home Assistant add-on

The same container image as `docker compose`, packaged as a Home Assistant add-on. The add-on
writes its options to `/data/options.json`; the application reads that file directly (environment
variables, when present, still win), so no s6-overlay or bashio scripts are required.

Published image: `ghcr.io/mpcoredeveloper/sharp-toyota-dashboard` (public, multi-arch amd64/arm64).
Manual: [`docs/MANUAL.md`](../docs/MANUAL.md) and
[`docs/SharpToyotaDashboard-Manual-1.2.0.pdf`](../docs/SharpToyotaDashboard-Manual-1.2.0.pdf).

## Install

1. Settings → Add-ons → Add-on store → ⋮ → **Repositories** → add this repository URL.
2. Install **Sharp Toyota Dashboard**.
3. Open the **Configuration** tab and fill in:
   - `toyota_username` / `toyota_password` — your MyToyota (Toyota Connected Services Europe) account.
   - `database_password` — long random string that encrypts `/data/toyotaclient.scdb`.
   - `dashboard_password` — optional UI password.
   - `ev_battery_capacity_kwh` — usable battery capacity (bZ4X profile default: 64).
   - `electricity_price_per_kwh` / `ev_ac_efficiency` / `ev_dc_efficiency` — cost and loss estimates.
   - `mqtt_host` / `mqtt_username` / `mqtt_password` — usually `core-mosquitto` and your MQTT credentials.
   - `enable_remote_commands` — leave `false` unless you want lock/unlock and climate buttons.
4. Start the add-on and click **Open Web UI**.

## Entities in Home Assistant

With `mqtt_host` set, the add-on publishes retained discovery messages and Home Assistant creates a
device per vehicle with status, charging, **energy (kWh/100 km, loss, cost, full-range)** sensors, binary
sensors and a `device_tracker`. A full retained JSON dump is available on `toyota/<vin>/state`. When
`enable_remote_commands` is on it also creates a `lock`, a climate `switch` and a refresh `button`.

Input topics `toyota/<vin>/input/charger_energy`, `.../ambient_temperature` and
`.../electricity_price` feed measured charging loss, temperature buckets and dynamic pricing.

See [`docs/HOME_ASSISTANT.md`](../docs/HOME_ASSISTANT.md) for the full entity list, topics and
automation examples.

## Building the image yourself

The add-on pulls `ghcr.io/mpcoredeveloper/sharp-toyota-dashboard`. Point `image:` in `config.yaml`
at your own registry if you build it locally:

```bash
docker build -t ghcr.io/<your-account>/sharp-toyota-dashboard:latest .
docker push ghcr.io/<your-account>/sharp-toyota-dashboard:latest
```
