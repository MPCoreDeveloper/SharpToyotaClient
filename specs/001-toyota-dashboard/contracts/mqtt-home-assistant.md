# Contract — Home Assistant MQTT integration

**Feature**: 001-toyota-dashboard | **Transport**: MQTT 3.1.1 via MQTTnet 5

Publishing is enabled when `HOMEASSISTANT__MQTT__HOST` is set (and `HomeAssistant:Enabled` is not
false). All discovery and state messages are **retained**; only commands are not.

## Topic layout

| Topic | Direction | Retained | Purpose |
|-------|-----------|----------|---------|
| `homeassistant/<component>/toyota_<vin>/<object_id>/config` | -> broker | yes | discovery payload |
| `toyota/bridge/availability` | -> broker | yes | `online` / `offline` (also the broker Last-Will) |
| `toyota/<vin>/sensor/<key>` | -> broker | yes | one topic per sensor value |
| `toyota/<vin>/binary_sensor/<key>` | -> broker | yes | `ON` / `OFF` |
| `toyota/<vin>/device_tracker/location` | -> broker | yes | `lat,lon` payload for the map card |
| `toyota/<vin>/lock/state` | -> broker | yes | `LOCKED` / `UNLOCKED` |
| `toyota/<vin>/lock/set` | <- broker | no | `LOCK` / `UNLOCK` (only when remote commands are enabled) |
| `toyota/<vin>/switch/climate/state` | -> broker | yes | `ON` / `OFF` |
| `toyota/<vin>/switch/climate/set` | <- broker | no | `ON` / `OFF` |
| `toyota/<vin>/button/refresh/set` | <- broker | no | `PRESS` |
`<component>` is `sensor`, `binary_sensor`, `lock`, `switch`, `device_tracker` or `button`.
`<object_id>` is stable per entity (e.g. `battery_level`), so restarts reuse the same entity.

## Entities per vehicle

| object_id | component | Unit / device class | Value |
|-----------|-----------|---------------------|-------|
| `battery_level` | sensor | `%`, `battery` | EV SOC |
| `fuel_level` | sensor | `%` | fuel level |
| `ev_range` | sensor | `km`, `distance` | electric range |
| `fuel_range` | sensor | `km`, `distance` | combustion range |
| `odometer` | sensor | `km`, `distance`, `total_increasing` | odometer |
| `charging_status` | sensor | — | raw status text |
| `minutes_to_full` | sensor | `min`, `duration` | remaining charge time |
| `climate_target` | sensor | `°C`, `temperature` | target temperature |
| `ambient_temperature` | sensor | `°C`, `temperature`, `measurement` | newest stored outside temperature (weather probe or input topic) |
| `location_name` | sensor | — | reverse-geocoded name from the API |
| `locked` | binary_sensor | `lock` | `ON` = locked |
| `climate_on` | binary_sensor | `power` | `ON` = climate running |
| `charging` | binary_sensor | `battery_charging` | `ON` = charging |
| `door_open` | binary_sensor | `door` | `ON` when any door is open |
| `window_open` | binary_sensor | `window` | `ON` when any window is open |
| `location` | device_tracker | — | `lat,lon` |
| `lock` | lock | — | commands `LOCK`/`UNLOCK` |
| `climate` | switch | — | commands `ON`/`OFF` |
| `refresh` | button | — | forces a sync |

`sensor`, `binary_sensor` and `device_tracker` entities are always published; `lock`, `switch` and
`button` only when `ENABLE_REMOTE_COMMANDS=true`.

## Discovery payload example

```json
{
  "name": "Battery level",
  "unique_id": "toyota_JTHJP5C27D5012345_battery_level",
  "state_topic": "toyota/JTHJP5C27D5012345/sensor/battery_level",
  "availability_topic": "toyota/bridge/availability",
  "unit_of_measurement": "%",
  "device_class": "battery",
  "state_class": "measurement",
  "device": {
    "identifiers": ["toyota_JTHJP5C27D5012345"],
    "name": "Yaris Cross",
    "manufacturer": "Toyota",
    "model": "Yaris Cross Hybrid",
    "sw_version": "SharpToyotaClient.Dashboard 1.0.0"
  },
  "origin": { "name": "SharpToyotaClient.Dashboard" }
}
```

## Command handling

- The publisher subscribes to `toyota/<vin>/lock/set`, `.../switch/climate/set` and
  `.../button/refresh/set` **only** when remote commands are enabled.
- Payloads are case-insensitive; `PRESS` triggers a cache-only refresh (never a wake).
- Unknown payloads are ignored and logged at debug level.
- Every accepted command writes a `sync_runs` row (`kind = command`) before republishing state.

## Availability

`online` is published after the first successful discovery publish; `offline` is set as the broker
Last-Will (`will` message on the CONNECT packet) and explicitly published on graceful shutdown.
The MQTT client uses a persistent session (`CleanSession = false`, client id
`toyota-dashboard-<hostname>`) so retained state survives dashboard restarts.
