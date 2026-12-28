# Contract: route plan API

**Feature**: 003-route-planner (phase 1) · Base path `/api`, authenticated like every other endpoint
when `dashboard_password` is set.

## POST /api/vehicles/{vin}/plan

Calculates a range/energy plan for one vehicle. Side-effect free: nothing is stored.

### Request

```json
{
  "origin":      { "latitude": 52.0907, "longitude": 5.1214 },
  "destination": { "latitude": 52.3702, "longitude": 4.8952 },
  "waypoints":   [ { "latitude": 52.2215, "longitude": 5.1762 } ],
  "departureUtc": "2026-12-28T09:00:00Z",
  "startSocPercent": 80,
  "reserveSocPercent": 10,
  "climateOn": true,
  "styleFactor": 1.0,
  "massKg": 1950,
  "provider": "brouter"
}
```

Every field except `origin` and `destination` is optional.

### Response 200

```json
{
  "vin": "VIN1",
  "profile": "bz4x",
  "provider": "brouter",
  "profileName": "car-eco",
  "distanceKm": 63.4,
  "durationMinutes": 58,
  "energyKwh": 12.9,
  "consumptionKwhPer100Km": 20.3,
  "startSocPercent": 80,
  "arrivalSocPercent": 59.8,
  "reserveSocPercent": 10,
  "feasible": true,
  "quality": "measured",
  "weather": "forecast",
  "elevation": "provider",
  "legs": [
    {
      "fromKm": 0, "toKm": 10, "distanceKm": 10,
      "energyKwh": 1.9, "socStart": 80, "socEnd": 77,
      "avgSpeedKmh": 62, "speedLimitKmh": 100, "roadClass": "trunk",
      "elevationGainM": 12, "elevationLossM": 4,
      "temperatureC": 6.5, "windSpeedKmh": 22, "headwindKmh": 14
    }
  ],
  "warnings": [
    { "code": "estimated_from_reference", "message": "..." }
  ],
  "asOfUtc": "2026-12-28T08:41:12Z"
}
```

### Errors

| Status | `code` | When |
|--------|--------|------|
| 400 | `invalid_request` | missing/equal coordinates, out-of-range SOC, too many waypoints |
| 400 | `not_an_ev` | the vehicle is not electric |
| 400 | `planning_disabled` | `PLANNING_PROVIDER=off` |
| 404 | `not_found` | unknown VIN |
| 423 | `locked` | the database is locked (same as the other endpoints) |
| 502 | `routing_unavailable` | the provider failed, timed out or returned no route |
| 502 | `route_too_long` | distance above the provider limit |

## GET /api/planning/providers

Reports which providers are configured, so the UI can hide the feature or show a hint.

```json
{
  "active": "brouter",
  "providers": [
    { "key": "brouter", "configured": true, "requiresApiKey": false },
    { "key": "openrouteservice", "configured": false, "requiresApiKey": true }
  ],
  "cacheMinutes": 10
}
```

## Notes

- Responses never contain coordinates of the weather samples at more than two decimals.
- The plan is deterministic for the same request + same cache window; the underlying forecast is not.
- `feasible: false` is a normal 200 answer: the caller decides what to do with it (phase 2 will add
  charging stops to make it feasible again).
