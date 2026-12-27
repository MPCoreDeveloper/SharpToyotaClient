# Sharp Toyota Dashboard — Home Assistant add-on

The same container image as `docker compose`, packaged as a Home Assistant add-on. The add-on
writes its options to `/data/options.json`; the application reads that file directly (environment
variables, when present, still win), so no s6-overlay or bashio scripts are required.

## Install

1. Settings → Add-ons → Add-on store → ⋮ → **Repositories** → add this repository URL.
2. Install **Sharp Toyota Dashboard**.
3. Open the **Configuration** tab and fill in:
   - `toyota_username` / `toyota_password` — your MyToyota (Toyota Connected Services Europe) account.
   - `database_password` — long random string that encrypts `/data/toyotaclient.scdb`.
   - `dashboard_password` — optional UI password.
   - `mqtt_host` / `mqtt_username` / `mqtt_password` — usually `core-mosquitto` and your MQTT credentials.
   - `enable_remote_commands` — leave `false` unless you want lock/unlock and climate buttons.
4. Start the add-on and click **Open Web UI**.

## Entities in Home Assistant

With `mqtt_host` set, the add-on publishes retained discovery messages and Home Assistant creates a
device per vehicle with sensors, binary sensors and a `device_tracker`. When
`enable_remote_commands` is on it also creates a `lock`, a climate `switch` and a refresh `button`.

See [`docs/HOME_ASSISTANT.md`](../docs/HOME_ASSISTANT.md) for the full entity list, topics and
automation examples.

## Building the image yourself

The add-on pulls `ghcr.io/mpcoredeveloper/sharp-toyota-dashboard`. Point `image:` in `config.yaml`
at your own registry if you build it locally:

```bash
docker build -t ghcr.io/<your-account>/sharp-toyota-dashboard:latest .
docker push ghcr.io/<your-account>/sharp-toyota-dashboard:latest
```
