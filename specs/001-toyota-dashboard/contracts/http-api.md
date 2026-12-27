# Contract — HTTP JSON API

**Feature**: 001-toyota-dashboard | **Base**: `http://<host>:8080`

Authentication: when `DASHBOARD_PASSWORD` is set, all `/api/*` routes require the dashboard cookie
(`POST /login` with the password). `/healthz` is always anonymous. Responses are `application/json`
with camelCase property names.

## GET /healthz

Anonymous liveness probe used by Docker and Home Assistant.

```json
{
  "status": "healthy",
  "database": true,
  "vehicles": 1,
  "lastSyncUtc": "2026-12-27T10:15:00Z",
  "mqtt": "connected"
}
```

Status values: `healthy`, `degraded` (database reachable, last sync failed), `unhealthy` (database
unavailable → HTTP 503).

## GET /api/vehicles

```json
[
  {
    "vin": "JTHJP5C27D5012345",
    "nickname": "Yaris Cross",
    "model": "Yaris Cross Hybrid",
    "isElectric": true,
    "supportsClimate": true,
    "supportsRemoteLock": true,
    "lastSeenUtc": "2026-12-27T10:15:00Z"
  }
]
```

## GET /api/vehicles/{vin}/latest

Returns the newest snapshot or `404` when the vehicle is unknown.

```json
{
  "vin": "JTHJP5C27D5012345",
  "capturedUtc": "2026-12-27T10:14:32Z",
  "source": "sync",
  "batteryLevel": 78,
  "fuelLevel": 42,
  "evRangeKm": 41.2,
  "fuelRangeKm": 310.0,
  "odometerKm": 48211.5,
  "chargingStatus": "NOT_CHARGING",
  "minutesToFull": null,
  "climateOn": false,
  "climateTargetC": 21.0,
  "locked": true,
  "openDoors": [],
  "openWindows": [],
  "latitude": 52.0907,
  "longitude": 5.1214,
  "locationName": "Utrecht, Netherlands"
}
```

## GET /api/vehicles/{vin}/trips?from=2026-11-01&to=2026-12-27&limit=100

`from`/`to` are inclusive `yyyy-MM-dd` dates (default: last 30 days). `limit` defaults to 100 and is
capped at 1000. Trips are ordered newest first.

```json
{
  "vin": "JTHJP5C27D5012345",
  "count": 1,
  "totalDistanceKm": 23.4,
  "totalDurationMinutes": 38,
  "trips": [
    {
      "tripId": "2026-12-24T08:12:00Z-abc123",
      "startedUtc": "2026-12-24T08:12:00Z",
      "endedUtc": "2026-12-24T08:50:00Z",
      "distanceKm": 23.4,
      "durationMinutes": 38,
      "avgSpeedKmh": 36.9,
      "maxSpeedKmh": 82.0,
      "fuelConsumedL": 1.1,
      "startLat": 52.0907,
      "startLon": 5.1214,
      "endLat": 52.2215,
      "endLon": 4.9512
    }
  ]
}
```

## GET /api/vehicles/{vin}/trips.csv?from=...&to=...

`text/csv` download, same filter semantics, header row:

```text
trip_id,started_utc,ended_utc,distance_km,duration_minutes,avg_speed_kmh,max_speed_kmh,fuel_consumed_l,start_lat,start_lon,end_lat,end_lon
```

## POST /api/vehicles/{vin}/refresh

Authenticated, rate-limited to one call per vehicle per 60 seconds. Triggers a wake + status read and
returns the stored snapshot (`200`) or `429` when the limit is hit. Returns `403` when remote control
is disabled **and** the request asks for `wake=true`; cache-only refresh is always allowed.

## POST /api/vehicles/{vin}/commands

Authenticated and requires `ENABLE_REMOTE_COMMANDS=true` (otherwise `403`).

```json
{ "command": "lock" }
```

Allowed commands: `lock`, `unlock`, `climate_start`, `climate_stop`, `charge_now`.

Responses: `202 {"accepted":true,"message":"..."}` on success, `409` when the vehicle reports the
capability is missing, `502` when the Toyota API fails.

## Error envelope

```json
{ "error": "forbidden", "message": "Remote commands are disabled (ENABLE_REMOTE_COMMANDS=false)." }
```

Error messages never include credentials, tokens or raw Toyota payloads.
