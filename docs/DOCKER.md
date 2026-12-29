# Docker deployment

> New to the project? Read the [Dutch manual](MANUAL.md) / [English manual](MANUAL-EN.md) or the
> [Dutch PDF](SharpToyotaDashboard-Manual-1.8.0.pdf) / [English PDF](SharpToyotaDashboard-Manual-EN-1.8.0.pdf)
> first. Configuration reference: [CONFIGURATION.md](CONFIGURATION.md).

## Quick start

```bash
cp .env.example .env      # fill in TOYOTA_* and SHARPCOREDB_PASSWORD
docker compose up -d --build
docker compose logs -f
```

Open <http://localhost:8080>.

## Published image

Every push to `master` that touches the dashboard sources builds and publishes a multi-arch image
(`linux/amd64`, `linux/arm64`) to the GitHub Container Registry:

```bash
docker pull ghcr.io/mpcoredeveloper/sharp-toyota-dashboard:latest
```

The Home Assistant variant is published separately as
`ghcr.io/mpcoredeveloper/sharp-toyota-dashboard-addon` with the same tags.

| Tag | Meaning |
|-----|---------|
| `latest` | newest build from `master` |
| `1.7.0` | version from `SharpToyotaClient.Dashboard.csproj` |
| `sha-<commit>` | immutable build of one commit |

Workflow: `.github/workflows/container.yml` (Buildx + QEMU, GHCR login with `GITHUB_TOKEN`, package
made public after the push). No registry credentials are needed to run the image.

## Home Assistant app

The same image is packaged in [`toyota_dashboard`](../toyota_dashboard) and installable as a Home
Assistant app. Add this repository under **Settings → Apps → Install app → ⋮ → Repositories**. The app
uses ingress (`ingress_port: 8080`) and the Supervisor handles authentication; the optional host port
is disabled by default. See [`toyota_dashboard/DOCS.md`](../toyota_dashboard/DOCS.md).

## What the image is

- Multi-stage build: `mcr.microsoft.com/dotnet/sdk:11.0` → `mcr.microsoft.com/dotnet/aspnet:11.0`.
- The default image runs as the built-in non-root `app` user (UID 1654). Compose uses a named volume,
  which Docker initializes with that ownership.
- The separate Home Assistant image (`sharp-toyota-dashboard-addon`) starts a minimal root entrypoint
  only to repair the Supervisor's bind-mounted `/data`, then `exec`s the application as `app` with
  `setpriv`. The application process is unprivileged there too.
- Listens on **8080** (`ASPNETCORE_HTTP_PORTS`), no HTTPS inside the container — terminate TLS in your
  reverse proxy (Caddy, Traefik, nginx, Home Assistant ingress).
- Health check runs `dotnet SharpToyotaClient.Dashboard.dll --healthcheck`, which performs one
  `GET /healthz` call. No curl/wget in the image.
- `/data` is the only stateful path: `toyotaclient.scdb` (encrypted history) and
  `toyota-tokens.json` (bearer-token cache, treated as a secret).
- `docker-compose.yml` uses the named volume `toyota-data`, so Docker initializes it with the image's
  `app` ownership. If you migrate an existing `./data` bind mount, run
  `sudo chown -R 1654:1654 ./data` once; the Home Assistant image handles this repair itself.

## Master password (database encryption)

The SharpCoreDB file is encrypted with a **master password**. It is resolved in this order:

1. `SHARPCOREDB_PASSWORD` (recommended for Docker/compose),
2. the Home Assistant app option `database_password`,
3. `<data>/master.key` — a generated or remembered key file with owner-only permissions (`0600`),
4. when the database **exists** but no password is available: the app starts **locked** and asks for the
   password on `/unlock` (optionally remembering it in `master.key`),
5. when the database is **new** and nothing is configured: a random 256-bit password is generated and
   written to `<data>/master.key` so a fresh container works without any configuration.

`/healthz` reports `status: locked` (HTTP 200, so the container stays healthy) plus the resolved
`masterKey` origin; Settings shows the origin and path. A wrong password never truncates or rewrites the
database.

**Trade-off:** the key file is plaintext on the volume. If an attacker can read `/data`, they can read the
key. Set `SHARPCOREDB_PASSWORD` and delete `master.key` when you want the password to live outside the
volume (that is the strongest setup).

## Toyota and MQTT credentials in the UI

Open **Settings** and fill in:

- *Toyota account* — e-mail + password. Stored in the encrypted database; the password gets an extra
  AES-256-GCM layer keyed from the master password. The dashboard value wins over
  `TOYOTA_USERNAME`/`TOYOTA_PASSWORD`; “Remove stored account” falls back to the environment values.
- *Home Assistant MQTT* — host, port, user, password, discovery prefix and state topic prefix. The
  publisher reconnects within ~15 seconds; no restart needed.

Passwords are write-only: they are never rendered back, never returned by the JSON API and never logged.

Development only: set `TOYOTA_CREDENTIALS_DIR` to a folder containing `ToyotaClientUsername.txt` and
`ToyotaClientPassword.txt` (for example `C:\Credentials`). It is ignored when the environment is
`Production`.

## Environment variables

| Variable | Default | Description |
|----------|---------|-------------|
| `TOYOTA_USERNAME` | — | MyToyota account e-mail (required) |
| `TOYOTA_PASSWORD` | — | MyToyota password (required) |
| `TOYOTA_API_KEY` | public OneApp key | Override the client key if Toyota rotates it |
| `TOYOTA_TIMEOUT_SECONDS` | `60` | HTTP timeout for Toyota calls |
| `DASHBOARD_DATA_DIR` | `/data` | Folder for the database and token cache |
| `SHARPCOREDB_PASSWORD` | unset | Master password; when empty a `master.key` file is used/generated, or the UI asks for it |
| `DASHBOARD_PASSWORD` | unset | Enables the cookie login for UI + API |
| `ENABLE_REMOTE_COMMANDS` | `false` | Lock/unlock, climate and charge commands |
| `SYNC_INTERVAL_MINUTES` | `5` | Background polling interval |
| `TRIP_LOOKBACK_DAYS` | `30` | Trip import window |
| `SNAPSHOT_RETENTION_DAYS` | `365` | Snapshot retention |
| `SERVICE_INTERVAL_KM` | `15000` | Service interval used by the reminder on the statistics page |
| `EV_BATTERY_CAPACITY_KWH` | `64` | Usable battery capacity; turns SOC% into kWh (override per vehicle in Settings) |
| `ELECTRICITY_PRICE_PER_KWH` | `0.30` | Price used for session and per-100-km cost |
| `EV_AC_EFFICIENCY` | `88` | AC charging efficiency (%) used when no meter counter is available |
| `EV_DC_EFFICIENCY` | `95` | DC charging efficiency (%) used when no meter counter is available |
| `ENERGY_LOOKBACK_DAYS` | `90` | Snapshot window for charging-session detection (capped at 120) |
| `MAP_TILES` | `true` | OpenStreetMap tiles under the trip route; `false` keeps the app fully self-contained |
| `HOMEASSISTANT__MQTT__HOST` | unset | Broker host; empty disables MQTT |
| `HOMEASSISTANT__MQTT__PORT` | `1883` | Broker port |
| `HOMEASSISTANT__MQTT__USERNAME` / `__PASSWORD` | unset | Broker credentials |
| `HOMEASSISTANT__MQTT__DISCOVERY_PREFIX` | `homeassistant` | Discovery prefix |
| `HOMEASSISTANT__MQTT__BASE_TOPIC` | `toyota` | State topic prefix |
| `HomeAssistant__Enabled` | `true` | Master switch for the publisher |

`ASPNETCORE_URLS`, `ASPNETCORE_HTTP_PORTS`, `TZ` and the standard .NET/ASP.NET variables work as
usual; `TZ` also drives the local timestamps in the UI.

## Reverse proxy notes

- The container trusts `X-Forwarded-For` / `X-Forwarded-Proto`.
- `SafeWebCore` sends `frame-ancestors 'none'`, so embedding the UI in an iframe is blocked by design
  (use a link or Home Assistant panel instead).
- HSTS and CSP `upgrade-insecure-requests` are emitted only for HTTPS requests, and the UI preference
  cookies get the `Secure` flag only over HTTPS. Plain HTTP on port 8080 (standalone Docker without a
  reverse proxy) therefore works out of the box; HTTPS directly or via `X-Forwarded-Proto` keeps the
  full hardening.

## Backup and restore

```bash
docker compose stop
rm -rf toyota-data-backup && mkdir toyota-data-backup
docker cp toyota-dashboard:/data/. toyota-data-backup/
docker compose start
```

Restore by stopping the container and copying the backup back:

```bash
docker compose stop
docker cp toyota-data-backup/. toyota-dashboard:/data/
docker compose start
```

With a host bind mount, archive the mounted directory instead. The `.scdb` file is AES-256-GCM
encrypted; restoring without `SHARPCOREDB_PASSWORD` is not possible.

## Upgrading

```bash
git pull
docker compose up -d --build
```

The schema is applied idempotently at startup (`CREATE TABLE IF NOT EXISTS`), so upgrades keep all
existing snapshots and trips. EV energy tables (`energy_sessions`, `trip_energy`, `meter_readings`,
`ambient_temperatures`) are derived and can be rebuilt from the snapshots + MQTT inputs.
