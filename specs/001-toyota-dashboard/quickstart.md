# Quick Start — Toyota Dashboard (operator)

**Feature**: 001-toyota-dashboard

## 1. Requirements

- Docker Engine 24+ with Compose (or Home Assistant OS with the add-on store)
- A MyToyota (Toyota Connected Services Europe) account
- Optional: an MQTT broker (Mosquitto) for Home Assistant

## 2. Docker Compose (recommended)

Create a folder, add `docker-compose.yml` (or copy it from this repository), then create `.env`:

```env
TOYOTA_USERNAME=you@example.com
TOYOTA_PASSWORD=your-password
SHARPCOREDB_PASSWORD=change-me-to-a-long-random-string
# Optional:
# DASHBOARD_PASSWORD=protect-the-ui
# ENABLE_REMOTE_COMMANDS=false
# SYNC_INTERVAL_MINUTES=5
# HOMEASSISTANT__MQTT__HOST=mosquitto
# HOMEASSISTANT__MQTT__USERNAME=mqtt
# HOMEASSISTANT__MQTT__PASSWORD=secret
```

Start it:

```bash
docker compose up -d
docker compose logs -f toyota-dashboard
```

Open <http://localhost:8080>. The first sync runs within a few seconds; the status card shows
"waiting for first sync" until then.

## 3. Home Assistant add-on

1. Add this repository as an add-on repository in Home Assistant (Settings → Add-ons → Add-on store →
   ⋮ → Repositories).
2. Install **Toyota Dashboard**, set the options (username, password, database password, MQTT host),
   start it and open the Web UI.

The add-on runs the same image as `docker compose`, so behaviour and data layout are identical.

## 4. Configuration reference

| Environment variable | Default | Purpose |
|----------------------|---------|---------|
| `TOYOTA_USERNAME` | — | MyToyota e-mail (required) |
| `TOYOTA_PASSWORD` | — | MyToyota password (required) |
| `TOYOTA_API_KEY` | public OneApp key | Override the client key |
| `DASHBOARD_DATA_DIR` | `/data` | Folder for `toyotaclient.scdb` + token cache |
| `SHARPCOREDB_PASSWORD` | unset | Database encryption password; empty → `master.key` (generated/remembered) or the unlock screen |
| `DASHBOARD_PASSWORD` | unset | Enables cookie login when set |
| `ENABLE_REMOTE_COMMANDS` | `false` | Enables lock/unlock + climate commands |
| `SYNC_INTERVAL_MINUTES` | `5` | Background poll interval |
| `TRIP_LOOKBACK_DAYS` | `30` | Trip sync window |
| `SNAPSHOT_RETENTION_DAYS` | `365` | Snapshot retention |
| `HOMEASSISTANT__MQTT__HOST` | unset | Broker host (enables HA publishing) |
| `HOMEASSISTANT__MQTT__PORT` | `1883` | Broker port |
| `HOMEASSISTANT__MQTT__USERNAME` / `__PASSWORD` | unset | Broker credentials |
| `HOMEASSISTANT__MQTT__DISCOVERY_PREFIX` | `homeassistant` | HA discovery prefix |
| `HOMEASSISTANT__MQTT__BASE_TOPIC` | `toyota` | State topic prefix |
| `HomeAssistant__Enabled` | `true` when a host is set | Master switch |

## 5. Verify

```bash
curl -s http://localhost:8080/healthz
curl -s -u : "http://localhost:8080/api/vehicles"        # anonymous when no DASHBOARD_PASSWORD
curl -s "http://localhost:8080/api/vehicles/<VIN>/latest"
```

Expected: `/healthz` returns `{"status":"healthy","database":true,...}`; the API returns the stored
vehicle list and the latest snapshot.

## 6. Backups

Stop the container and copy the `data/` folder (or use `docker run --rm -v $PWD/data:/data alpine tar czf - /data`).
The `.scdb` file is encrypted; the `SHARPCOREDB_PASSWORD` is required to read it.

## 7. Troubleshooting

| Symptom | Cause | Fix |
|---------|-------|-----|
| `SHARPCOREDB_PASSWORD is required` in logs | Missing encryption password | Set the variable; it is mandatory by design |
| "Toyota sign-in failed" card | Wrong credentials or blocked account | Verify in the MyToyota app, check logs for `AuthenticationException` |
| Home Assistant shows no device | MQTT not configured or discovery disabled | Set `HOMEASSISTANT__MQTT__HOST`; check topics with `mosquitto_sub -t 'homeassistant/#' -v` |
| Values are hours old | API rate limit / parked vehicle not waking | This is intentional; press **Refresh** to force a wake |
| Commands greyed out | Remote control disabled | Set `ENABLE_REMOTE_COMMANDS=true` and restart |
