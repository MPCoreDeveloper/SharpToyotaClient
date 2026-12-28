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
2. Install **Sharp Toyota Dashboard**, version **1.7.0** or newer.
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

## Vehicle profiles (16 presets)

Toyota's API does not report the trim, wheels, roof or on-board charger, so pick the exact car per
VIN in **Settings → EV energy**. `Automatic` matches the model name and model year the API returns.
The usable capacity field stays editable for a calibrated value and always wins from the preset.

| Preset | Car | Usable / gross | AC | DC | kWh/100 km |
|---|---|---|---:|---:|---:|
| `bz4x` *(auto)* | bZ4X 2022–2024 | 64.0 / 71.4 | 11 kW · 3-phase | 150 kW | 18.3 |
| `bz4x-2022-1phase` | bZ4X 2022–2024 early cars | 64.0 / 71.4 | 6.6 kW · 1-phase | 150 kW | 18.3 |
| `bz4x-2022-launch-edition` | 2022 Launch Edition · 20" · glass roof | 64.0 / 71.4 | 6.6 kW · 1-phase | 150 kW | **19.4** |
| `bz4x-2022-launch-edition-3phase` | same trim, 3-phase charger | 64.0 / 71.4 | 11 kW · 3-phase | 150 kW | **19.4** |
| `bz4x-2022-awd` | bZ4X 2022–2024 AWD | 64.0 / 71.4 | 11 kW · 3-phase | 150 kW | 18.6 |
| `bz4x-2025-577` | bZ4X 2025+ 57.7 kWh | 54.0 / 57.7 | 11 kW · 3-phase | 150 kW | 17.7 |
| `bz4x-2025-731-11` | bZ4X 2025+ 73.1 kWh | 69.0 / 73.1 | 11 kW · 3-phase | 150 kW | 17.9 |
| `bz4x-2025-731-22` | bZ4X 2025+ 73.1 kWh high grade | 69.0 / 73.1 | 22 kW · 3-phase | 150 kW | 17.9 |
| `bz4x-2025-awd-22` | bZ4X 2025+ AWD 73.1 kWh | 69.0 / 73.1 | 22 kW · 3-phase | 150 kW | 18.4 |
| `bz4x-touring` *(auto)* | bZ4X Touring 2026 | 71.0 / 74.7 | 11 kW · 3-phase | 150 kW | 17.8 |
| `bz4x-touring-awd-22` | bZ4X Touring 2026 AWD | 71.0 / 74.7 | 22 kW · 3-phase | 150 kW | 18.4 |
| `chrplus` *(auto)* | C-HR+ 2026 | 54.0 / 57.7 | 11 kW · 3-phase | 150 kW | 16.6 |
| `chrplus-577` | C-HR+ 57.7 kWh | 54.0 / 57.7 | 11 kW · 3-phase | 150 kW | 16.6 |
| `chrplus-77-11` | C-HR+ 77 kWh | 72.0 / 77.0 | 11 kW · 3-phase | 150 kW | 16.7 |
| `chrplus-77-22` | C-HR+ 77 kWh high grade | 72.0 / 77.0 | 22 kW · 3-phase | 150 kW | 16.7 |
| `chrplus-77-awd-22` | C-HR+ AWD 77 kWh | 72.0 / 77.0 | 22 kW · 3-phase | 150 kW | 18.7 |

Two clarifications:

- **There is no 64 kWh gross bZ4X.** 64 kWh is the usable part of the 71.4 kWh pack; a 64 kWh gross
  preset would corrupt every kWh, loss and cost figure.
- **Toyota ships no 2-phase charger.** It is 6.6 kW single-phase or 11/22 kW three-phase; using two
  phases of a three-phase supply is a wallbox decision, not a car profile.

## Interface

- Responsive cockpit layout: sticky sidebar on desktop, off-canvas drawer on mobile.
- **System / dark / light / high-contrast** themes, with WCAG-AA contrast and a high-contrast mode
  that uses 2 px borders and a 3 px focus ring.
- **English, Dutch, German, French and Spanish** UI from gettext `.po` catalogs. The browser
  `Accept-Language` header decides by default; a manual choice is stored in a cookie and wins.

## Building the image yourself

The add-on pulls `ghcr.io/mpcoredeveloper/sharp-toyota-dashboard`. Point `image:` in `config.yaml`
at your own registry if you build it locally:

```bash
docker build -t ghcr.io/<your-account>/sharp-toyota-dashboard:latest .
docker push ghcr.io/<your-account>/sharp-toyota-dashboard:latest
```
