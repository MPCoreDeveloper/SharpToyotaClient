# Sharp Toyota Dashboard — Home Assistant app

The same dashboard as `docker compose`, packaged as a Home Assistant app (formerly called an add-on)
with a small `/data`-ownership wrapper. The app writes its options to `/data/options.json`; the
application reads that file directly
(environment variables, when present, still win), so no s6-overlay or bashio scripts are required.

[![Open your Home Assistant instance and show the add app repository dialog with a specific repository URL pre-filled.](https://my.home-assistant.io/badges/supervisor_add_addon_repository.svg)](https://my.home-assistant.io/redirect/supervisor_add_addon_repository/?repository_url=https%3A%2F%2Fgithub.com%2FMPCoreDeveloper%2FSharpToyotaClient)

Published image: `ghcr.io/mpcoredeveloper/sharp-toyota-dashboard-addon` (public, multi-arch
amd64/arm64). It is the Home Assistant variant of the main dashboard image and adds the root-to-`app`
entrypoint needed for the Supervisor's root-owned `/data` bind mount.
The app uses **Home Assistant ingress**: the UI appears under **Open Web UI** and can be pinned to the
sidebar. No host port is exposed by default, so Home Assistant handles authentication.

Full app documentation: [`DOCS.md`](DOCS.md). Manual: [`docs/MANUAL.md`](../docs/MANUAL.md),
[`docs/MANUAL-EN.md`](../docs/MANUAL-EN.md) and the PDFs in [`docs`](../docs).

## Install

1. Settings → Apps → Install app → ⋮ → **Repositories** → add this repository URL.
   On older Home Assistant: Settings → Add-ons → Add-on store → ⋮ → **Repositories**.
2. Install **Sharp Toyota Dashboard**, version **1.3.0** or newer.
3. Open the **Configuration** tab and fill in:
   - `toyota_username` / `toyota_password` — your MyToyota (Toyota Connected Services Europe) account.
   - `database_password` — long random string that encrypts `/data/toyotaclient.scdb`.
   - `dashboard_password` — leave empty with ingress; set it only when enabling the optional direct port.
   - `ev_battery_capacity_kwh` — usable battery capacity (bZ4X profile default: 64).
   - `electricity_price_per_kwh` / `ev_ac_efficiency` / `ev_dc_efficiency` — cost and loss estimates.
   - `mqtt_host` / `mqtt_username` / `mqtt_password` — usually `core-mosquitto` and your MQTT credentials.
   - `enable_remote_commands` — leave `false` unless you want lock/unlock and climate buttons.
4. Start the app and click **Open Web UI**. Enable **Show in sidebar** for a permanent Toyota entry.

The app declares `services: mqtt:want` and a `/healthz` watchdog. Backups use `backup: cold` so the
single-file SharpCoreDB database is consistent.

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
