# Home Assistant integration

> Full install/use guide: [Dutch](MANUAL.md) / [English](MANUAL-EN.md) ·
> [PDF NL](SharpToyotaDashboard-Manual-1.7.0.pdf) / [PDF EN](SharpToyotaDashboard-Manual-EN-1.7.0.pdf).
> Configuration reference: [CONFIGURATION.md](CONFIGURATION.md).

The dashboard publishes **MQTT discovery** payloads, so Home Assistant creates a device per vehicle
with zero manual YAML. It works with the Mosquitto app (formerly add-on) or any external broker.

## 0. Install as a Home Assistant app

The repository is a valid Home Assistant app repository. Add
`https://github.com/MPCoreDeveloper/SharpToyotaClient` under **Settings → Apps → Install app → ⋮ →
Repositories**, install **Sharp Toyota Dashboard** and open it through **ingress** (**Open Web UI** or
the sidebar). The app uses `ingress: true`, a `/healthz` watchdog and `backup: cold`; no host port is
exposed by default. See [`toyota_dashboard/DOCS.md`](../toyota_dashboard/DOCS.md) for the option
reference. Set `mqtt_host` to `core-mosquitto` (or your broker) when using MQTT.

## 1. Connect the dashboard

Either save the broker in **Settings → Home Assistant MQTT** (recommended: reconnects within ~15 seconds,
no restart) or use environment variables:

```env
HOMEASSISTANT__MQTT__HOST=core-mosquitto   # Mosquitto app hostname, or your broker IP/hostname
HOMEASSISTANT__MQTT__PORT=1883
HOMEASSISTANT__MQTT__USERNAME=mqtt
HOMEASSISTANT__MQTT__PASSWORD=your-broker-password
HOMEASSISTANT__MQTT__DISCOVERY_PREFIX=homeassistant
HOMEASSISTANT__MQTT__BASE_TOPIC=toyota
```

Restart the container. The log shows `MQTT connected` and `Published N Home Assistant entities for
<VIN>`. Entities appear under **Settings → Devices & services → MQTT** within a few seconds.

## 2. Entities

| Entity | Type | Unit / class |
|--------|------|--------------|
| Battery level | sensor | `%`, battery |
| Charging power | sensor | `kW`, power |
| Electric range | sensor | `km`, distance |
| Consumption | sensor | `kWh/100 km` |
| Charging loss | sensor | `%` |
| Energy cost | sensor | `€/100 km` |
| Energy charged | sensor | `kWh`, energy |
| Energy driven | sensor | `kWh`, energy |
| Standby drain | sensor | `kWh`, energy |
| Climate energy | sensor | `kWh`, energy |
| Last charge energy | sensor | `kWh`, energy |
| Last charge loss | sensor | `%` |
| Estimated full range | sensor | `km`, distance |
| Odometer | sensor | `km`, distance, total_increasing |
| Charging status | sensor | raw Toyota status text |
| Minutes to full | sensor | `min`, duration |
| Climate target | sensor | `°C`, temperature |
| Outside temperature | sensor | `°C`, temperature |
| Location name | sensor | reverse-geocoded name from Toyota |
| Locked | binary_sensor | lock |
| Climate running | binary_sensor | power |
| Charging | binary_sensor | battery_charging |
| Door open | binary_sensor | door |
| Window open | binary_sensor | window |
| Location | device_tracker | GPS (`lat,lon`) |
| Doors (lock) | lock | only with `ENABLE_REMOTE_COMMANDS=true` |
| Climate control | switch | only with `ENABLE_REMOTE_COMMANDS=true` |
| Refresh | button | only with `ENABLE_REMOTE_COMMANDS=true` |

**Outside temperature** mirrors the newest stored reading: either the weather probe (Settings → Ambient
temperature source, EVs only) or an inbound `<base>/<vin>/input/ambient_temperature`. It refreshes with
every sync cycle and within ~15 seconds after an MQTT input. The value is skipped until a first reading
exists, and `ambientTemperatureUtc` in the JSON dump tells you how old it is.

## 3. Topics

| Topic | Direction | Retained | Payload |
|-------|-----------|----------|---------|
| `homeassistant/<component>/toyota_<vin>/<object>/config` | → | yes | discovery |
| `toyota/bridge/availability` | → | yes | `online` / `offline` |
| `toyota/<vin>/sensor/<object>` | → | yes | value |
| `toyota/<vin>/binary_sensor/<object>` | → | yes | `ON` / `OFF` |
| `toyota/<vin>/device_tracker/location` | → | yes | `lat,lon` |
| `toyota/<vin>/lock/state` | → | yes | `LOCKED` / `UNLOCKED` |
| `toyota/<vin>/lock/set` | ← | no | `LOCK` / `UNLOCK` |
| `toyota/<vin>/switch/climate/state` | → | yes | `ON` / `OFF` |
| `toyota/<vin>/switch/climate/set` | ← | no | `ON` / `OFF` |
| `toyota/<vin>/button/refresh/set` | ← | no | `PRESS` |
| `toyota/<vin>/state` | out | yes | full JSON dump (snapshot + energy summary + outside temperature + raw payload when stored) |
| `toyota/<vin>/input/charger_energy` | in | no | cumulative wallbox kWh |
| `toyota/<vin>/input/ambient_temperature` | in | no | °C |
| `toyota/<vin>/input/electricity_price` | in | no | €/kWh |

## 3b. Full JSON dump and data inputs

`toyota/<vin>/state` (retained) carries one JSON object with the snapshot, the derived energy summary
and the raw Toyota payload when one was stored. Use it in templates or Node-RED when the individual
discovery sensors are not enough.

Publish these input topics to improve the calculations:

- `toyota/<vin>/input/charger_energy` — cumulative kWh from your wallbox. The dashboard takes the delta
  per charging session, so charging loss becomes **measured** instead of estimated.
- `toyota/<vin>/input/ambient_temperature` — outdoor temperature, used for the temperature/efficiency
  breakdown on the Energy page **and** published back as the **Outside temperature** sensor. Without an
  outdoor sensor, set `WEATHER_PROVIDER=open-meteo` (or the app option **Ambient temperature source**)
  and the dashboard fetches the air temperature itself at the car's rounded position; your MQTT value
  still wins while it is fresh.
- `toyota/<vin>/input/electricity_price` — updates the €/kWh used for cost.

Example automation (replace `VIN` with the car's VIN):

```yaml
automation:
  - alias: Toyota - feed wallbox and temperature
    trigger:
      - platform: time_pattern
        minutes: "/5"
    action:
      - service: mqtt.publish
        data:
          topic: toyota/VIN/input/charger_energy
          payload: "{{ states('sensor.wallbox_total_energy') }}"
      - service: mqtt.publish
        data:
          topic: toyota/VIN/input/ambient_temperature
          payload: "{{ states('sensor.outdoor_temperature') }}"
```

The counter must be cumulative. A single session can also be corrected in the Energy page or with
`POST /api/vehicles/{vin}/charging/{sessionId}/meter` (`{"meterKwh": 42.1}`).

`availability` is also the broker Last-Will topic, so a crashed container marks every entity
unavailable instead of leaving stale values.

Derived energy sensors (consumption, charging loss, cost, energy charged/driven/standby/climate and
estimated full range) cover the **last 30 days**. The full JSON dump on `toyota/<vin>/state` carries
the same summary with its calculation timestamp.

## 4. Example automations

Pre-warm the car on weekday mornings when it is cold and plugged in:

```yaml
automation:
  - alias: Toyota - preheat before commute
    trigger:
      - platform: time
        at: "07:15:00"
    condition:
      - condition: time
        weekday: [mon, tue, wed, thu, fri]
      - condition: numeric_state
        entity_id: sensor.yaris_cross_battery_level
        below: 90
    action:
      - service: switch.turn_on
        target:
          entity_id: switch.yaris_cross_climate_control
```

Notify when a door is left open after parking:

```yaml
automation:
  - alias: Toyota - door left open
    trigger:
      - platform: state
        entity_id: binary_sensor.yaris_cross_door_open
        to: "on"
        for: "00:10:00"
    action:
      - service: notify.mobile_app_phone
        data:
          message: "A door of the Toyota is still open."
```

Track mileage for maintenance:

```yaml
sensor:
  - platform: template
    sensors:
      toyota_service_due_in_km:
        friendly_name: "Service due in"
        unit_of_measurement: km
        value_template: >-
          {{ (50000 - states('sensor.yaris_cross_odometer') | float(0)) | round(0) }}
```

## 5. Troubleshooting

| Symptom | Check |
|---------|-------|
| No device appears | `docker logs` for `MQTT connected`; subscribe with `mosquitto_sub -h <broker> -t 'homeassistant/#' -v` |
| Entities are `unavailable` | The dashboard stopped or lost the broker; availability is `offline` |
| Lock/switch missing | `ENABLE_REMOTE_COMMANDS=true` (and `Vehicle.RemoteServiceCapabilities`) |
| Values do not change | Poll interval (`SYNC_INTERVAL_MINUTES`) and whether Toyota returns cached data for a parked car |
| Duplicate devices | Two containers with the same `ClientId`; give each instance a unique `ClientId` |

The dashboard is an independent community project and is not affiliated with Toyota.
