# Troubleshooting

Symptom → likely cause → fix. Start with the logs and `/healthz`:

```bash
docker compose ps
docker compose logs -f --tail=200
curl -s http://localhost:8080/healthz | jq
```

## Toyota and sync

| Symptom | Cause | Fix |
|---------|-------|-----|
| Toyota sign-in fails | wrong password, MFA, non-EU account | verify in the MyToyota app; use an EU Connected Services account; check logs for 401/403 |
| No vehicles | account without a car, API change | `GET /api/vehicles`; check logs for gateway errors |
| Dashboard stays empty | first sync not finished | wait or press **Refresh now** |
| `Stale` badge | car asleep or gateway cache old | manual refresh; do not force a 12V wake repeatedly |
| Sync runs fail but old data shows | Toyota unreachable | expected degradation; the UI keeps the last snapshot |
| Trips missing | trip sync due every 6 h; lookback window | wait, or refresh; check `TRIP_LOOKBACK_DAYS` |
| Odometer/range empty | car reports no telemetry | capability issue; check the raw payload/logs |

## Database and auth

| Symptom | Cause | Fix |
|---------|-------|-----|
| App starts locked | no master key available | set `SHARPCOREDB_PASSWORD`, add `master.key`, or `/unlock` |
| `423 Locked` from API | database locked | unlock in the UI |
| Wrong master password | key does not match the file | use the original key; the file cannot be recovered without it |
| `401` from API | `DASHBOARD_PASSWORD` is set | log in through the UI first |
| Login loop | wrong cookie domain/proxy headers | set `X-Forwarded-Proto`/host correctly in the proxy |
| Data lost after reset | `toyota-data` volume removed | restore from backup + key |

## EV energy

| Symptom | Cause | Fix |
|---------|-------|-----|
| Consumption too low/high | wrong usable capacity | set the correct net kWh per vehicle |
| No charging sessions | no active `CHARGING` snapshot | check sync interval and Toyota status; a sleeping car may not report |
| Charging loss stays estimated | no wallbox/manual reading | publish `input/charger_energy` or type a meter value |
| Charging loss absurdly high | Wh vs kWh, non-cumulative sensor, capacity wrong | fix the input; check the session source badge |
| Temperature buckets empty | no ambient input | publish `input/ambient_temperature` |
| Charging curve empty | too few positive SOC intervals | longer/DC session; 1% SOC makes AC coarse |
| Full-range trend missing | fewer than 3 samples/month | wait for more history; 20–95% SOC only |
| ETA looks optimistic | uses average power, taper not modelled | treat as an estimate; the DC taper extends the tail |
| No trip energy for short trips | SOC resolution + sanity range | expected; rows are marked `estimate` |

## MQTT and Home Assistant

| Symptom | Cause | Fix |
|---------|-------|-----|
| No HA device | broker/credentials/discovery | logs on `MQTT connected`; `mosquitto_sub -t 'homeassistant/#' -v` |
| Entities unavailable | container stopped or broker lost | availability is `offline`; restart/publish |
| Missing lock/switch | commands disabled or unsupported | `ENABLE_REMOTE_COMMANDS=true` and check capabilities |
| Input values ignored | wrong topic/payload | exact topic, numeric value, kWh/°C/€ |
| Duplicate devices | two containers, same client id | unique client id per instance |
| Old values after reconnect | broker retains stale messages | republish discovery/state; restart publisher |

## Container

| Symptom | Cause | Fix |
|---------|-------|-----|
| Container unhealthy | app not started / DB / port | `docker logs`; check `/data` permissions |
| Port already in use | host port conflict | change the host side of `-p` |
| `no such file` on start | missing `/data` mount | use the `toyota-data` named volume or a directory owned by `1654:1654` |
| High CPU/memory | very short sync, large DB, many tabs | raise interval, lower retention, restart |
| Image pull denied | private registry/old login | the GHCR package is public; `docker logout` and retry |

## Handy commands

```bash
docker exec -it toyota-dashboard dotnet SharpToyotaClient.Dashboard.dll --healthcheck
docker exec -it toyota-dashboard ls -la /data
curl -s http://localhost:8080/api/vehicles | jq
curl -s "http://localhost:8080/api/vehicles/<VIN>/energy?days=30" | jq '.summary'
mosquitto_sub -h <broker> -t 'toyota/<vin>/state' -v
```

## Known limitations

- Toyota exposes no kWh counters; capacity + SOC is the model.
- SOC is reported in 1% steps, so short trips and AC curves are coarse.
- MQTT `input/*` is numeric only.
- The dashboard is EV-first: fuel/ICE data is intentionally absent.
- Charging AC/DC classification is a ≥ 30 kW heuristic.

For the full Dutch guide see [MANUAL.md](MANUAL.md); for configuration see
[CONFIGURATION.md](CONFIGURATION.md).
