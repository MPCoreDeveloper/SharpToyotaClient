# Dashboard HTTP API

The dashboard exposes a small read/write JSON API next to the Blazor UI. The API is meant for scripts,
Home Assistant REST sensors, Node-RED and debugging.

## Authentication

- `GET /healthz` is anonymous.
- Without `DASHBOARD_PASSWORD` the API is open on the trusted network.
- With `DASHBOARD_PASSWORD` the same cookie session as the UI is required (browser login).
- A locked database returns **423 Locked**; unlock it at `/unlock` first.
- Errors use `{"error":"code","message":"..."}`.

Manual refresh is throttled to one request per vehicle per 60 seconds.

## Endpoints

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/healthz` | Liveness, status and master-key origin |
| GET | `/api/vehicles` | Stored vehicles |
| GET | `/api/vehicles/{vin}/latest` | Newest snapshot |
| GET | `/api/vehicles/{vin}/trips?from=&to=&limit=` | Trips decorated with `energyKwh`/`kwhPer100Km` |
| GET | `/api/vehicles/{vin}/trips.csv?from=&to=` | CSV export |
| GET | `/api/vehicles/{vin}/energy?days=30` | Energy report (summary, budget, sessions, buckets, daily, battery health) |
| GET | `/api/vehicles/{vin}/charging/sessions?days=90&limit=` | Charging sessions |
| GET | `/api/vehicles/{vin}/charging/{sessionId}/curve` | Charging curve (SOC + power per snapshot) |
| POST | `/api/vehicles/{vin}/charging/{sessionId}/meter` | Manual kWh reading for one session |
| POST | `/api/vehicles/{vin}/energy/charger` | Cumulative wallbox counter |
| POST | `/api/vehicles/{vin}/energy/ambient` | Ambient temperature |
| POST | `/api/vehicles/{vin}/refresh?wake=true` | Manual refresh |
| POST | `/api/vehicles/{vin}/commands` | Remote command (opt-in) |

Dates are `YYYY-MM-DD` and inclusive. `days` is 1–365.

## Examples

```bash
# Vehicles and latest snapshot
curl -s http://localhost:8080/api/vehicles | jq
curl -s http://localhost:8080/api/vehicles/VIN/latest | jq

# Trips with energy
curl -s "http://localhost:8080/api/vehicles/VIN/trips?from=2026-12-01&to=2026-12-27&limit=50" | jq
curl -s "http://localhost:8080/api/vehicles/VIN/trips.csv?from=2026-12-01&to=2026-12-27" -o trips.csv

# Energy report
curl -s "http://localhost:8080/api/vehicles/VIN/energy?days=30" | jq '.summary, .budget'

# Sessions and one charging curve
curl -s "http://localhost:8080/api/vehicles/VIN/charging/sessions?days=90&limit=20" | jq
curl -s "http://localhost:8080/api/vehicles/VIN/charging/SESSION_ID/curve" | jq '.count, .points[0:3]'

# Manual meter, wallbox counter, ambient temperature
curl -X POST http://localhost:8080/api/vehicles/VIN/charging/SESSION_ID/meter \
  -H "Content-Type: application/json" -d '{"meterKwh": 28.4}'
curl -X POST http://localhost:8080/api/vehicles/VIN/energy/charger \
  -H "Content-Type: application/json" -d '{"kwh": 12453.7, "source": "charger"}'
curl -X POST http://localhost:8080/api/vehicles/VIN/energy/ambient \
  -H "Content-Type: application/json" -d '{"tempC": 7.5}'

# Refresh and commands
curl -X POST "http://localhost:8080/api/vehicles/VIN/refresh?wake=false"
curl -X POST http://localhost:8080/api/vehicles/VIN/commands \
  -H "Content-Type: application/json" -d '{"command":"lock"}'
```

## Energy report shape

`parameters` contains the effective per-vehicle settings, including the selected profile name, gross
battery capacity and AC phase count (when the profile knows them).

```json
{
  "vin": "VIN",
  "fromUtc": "2026-11-27T15:00:00+00:00",
  "toUtc": "2026-12-27T15:00:00+00:00",
  "parameters": {
    "batteryCapacityKwh": 64,
    "pricePerKwh": 0.3,
    "acEfficiencyPercent": 88,
    "dcEfficiencyPercent": 95,
    "referenceKwhPer100Km": 18.3,
    "profileName": "Toyota bZ4X",
    "maxAcPowerKw": 11,
    "maxDcPowerKw": 150,
    "grossBatteryKwh": 71.4,
    "acPhases": 3
  },
  "summary": {
    "sessionCount": 6,
    "chargedKwh": 184.2,
    "meteredKwh": 202.8,
    "lossKwh": 18.6,
    "lossPercent": 9.2,
    "drivingKwh": 161.7,
    "distanceKm": 903.4,
    "kwhPer100Km": 17.9,
    "cost": 60.84,
    "costPer100Km": 6.73,
    "lastSessionKwh": 25.6,
    "lastSessionLossPercent": 9.9,
    "lastSessionPowerKw": 9.9,
    "estimatedFullRangeKm": 436,
    "lastSessionIsOpen": false
  },
  "budget": {
    "drivingKwh": 161.7,
    "climateKwh": 4.8,
    "standbyKwh": 9.1,
    "chargingLossKwh": 18.6,
    "totalKwh": 194.2
  },
  "sessions": [],
  "trips": [],
  "daily": [],
  "temperatureBuckets": [],
  "speedBuckets": [],
  "batteryHealth": []
}
```

`meterSource` on a session is `meter`, `manual` or `estimated`. `method` on a trip energy row is `soc` or
`estimate`.

## Commands

`POST /api/vehicles/{vin}/commands` accepts:

```json
{"command":"lock"}
```

Allowed values: `lock`, `unlock`, `climate_start`, `climate_stop`, `charge_now`. Requires
`ENABLE_REMOTE_COMMANDS=true`; otherwise **403**. Toyota failures return **502**.

## Related

- [DASHBOARD.md](DASHBOARD.md) — behaviour and calculations
- [CONFIGURATION.md](CONFIGURATION.md) — all environment/add-on options
- [HOME_ASSISTANT.md](HOME_ASSISTANT.md) — MQTT alternative to this API
