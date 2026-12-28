# Quickstart: EV route & range planner (phase 1)

## Configuration

```env
# Keyless default. Use "openrouteservice" with ROUTING_API_KEY, or "off" to disable.
PLANNING_PROVIDER=brouter
# Self-hosted BRouter (or any compatible base) instead of brouter.de
# PLANNING_BASE_URL=http://brouter:17777
PLANNING_PROFILE=car-eco
# ROUTING_API_KEY=...            # only for openrouteservice
PLANNING_RESERVE_SOC=10
PLANNING_MASS_KG=1950
PLANNING_CACHE_MINUTES=10
```

Home Assistant app: the same names work as options; nothing is required, the planner is on demand
only and never polls.

## Try it

```bash
curl -s -X POST http://localhost:8080/api/vehicles/<VIN>/plan \
  -H 'Content-Type: application/json' \
  -d '{
        "origin":      { "latitude": 52.0907, "longitude": 5.1214 },
        "destination": { "latitude": 52.3702, "longitude": 4.8952 },
        "startSocPercent": 80
      }' | jq
```

What to look at:

- `energyKwh` / `consumptionKwhPer100Km` — the prediction for this car, not a generic EV.
- `arrivalSocPercent` and `feasible` — does it fit with the reserve?
- `quality` — `measured` (own buckets), `mixed` (speed measured, temperature from the reference
  curve) or `estimated_from_reference` (no trips yet).
- `weather` / `elevation` — `forecast`/`provider`, or the reason it was skipped.
- `legs[]` — per ~10 km bucket the SOC drop and the wind that caused it.
- `warnings[]` — reserve breach, extreme headwind, missing data.

Provider state:

```bash
curl -s http://localhost:8080/api/planning/providers | jq
```

## Tests

```bash
dotnet test tests/SharpToyotaClient.Dashboard.Tests --filter 'FullyQualifiedName~Route'
```

The parsers are tested with canned BRouter/ORS payloads and the model with synthetic routes, so the
suite runs without internet and without an API key.

## Troubleshooting

| Symptom | Check |
|---------|-------|
| `planning_disabled` | `PLANNING_PROVIDER` is `off`; unset it to get the default `brouter` |
| `routing_unavailable` | egress to `brouter.de` (or your base URL) is blocked, or the provider is down |
| `weather: unavailable` | Open-Meteo not reachable; the plan is still valid, just without wind/temperature |
| `estimated_from_reference` | fewer than ~10 measured trips; the preset reference is used instead |
| `feasible: false` | start SOC too low for this route — phase 2 will add charging stops |
| Slow first plan | 2 network calls (route + forecast); repeats within 10 minutes hit the route cache |
