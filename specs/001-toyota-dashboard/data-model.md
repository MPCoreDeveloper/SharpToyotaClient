# Phase 1 — Data Model (SharpCoreDB)

> **EV-first note:** `fuel_level`, `fuel_range_km` (snapshots) and `fuel_consumed_l` (trips) are legacy
> columns. The dashboard no longer reads or writes them; EV energy lives in the derived tables documented
> in `docs/DASHBOARD.md` (`energy_sessions`, `trip_energy`, `meter_readings`, `ambient_temperatures`,
> `energy_session_overrides`).

**Feature**: 001-toyota-dashboard | **Database**: `toyotaclient.scdb` (single file, AES-256-GCM)

All timestamps are stored as ISO-8601 UTC strings (`yyyy-MM-ddTHH:mm:ssZ`) so they sort
lexicographically and survive round-trips through `Dictionary<string, object>`.
Numeric columns are `REAL` unless an integer is meaningful. Optional values are `NULL`.

## Tables

### vehicles

| Column | Type | Notes |
|--------|------|-------|
| vin | TEXT PRIMARY KEY | 17-character VIN |
| nickname | TEXT NULL | from the API |
| model | TEXT NULL | description/model name |
| year | INTEGER NULL | model year when reported |
| is_electric | INTEGER | 0/1 capability flag |
| supports_climate | INTEGER | 0/1 |
| supports_remote_lock | INTEGER | 0/1 |
| first_seen_utc | TEXT | first sync |
| last_seen_utc | TEXT | last successful sync |

### vehicle_snapshots

| Column | Type | Notes |
|--------|------|-------|
| id | TEXT PRIMARY KEY | ULID-style id (`SnapshotId.New()`) |
| vin | TEXT | FK to vehicles |
| captured_utc | TEXT | source timestamp (or sync time) |
| stored_utc | TEXT | when the row was written |
| source | TEXT | `sync`, `manual`, `command` |
| battery_level | INTEGER NULL | EV SOC % |
| fuel_level | INTEGER NULL | fuel % |
| ev_range_km | REAL NULL | normalised to km |
| fuel_range_km | REAL NULL | normalised to km |
| odometer_km | REAL NULL | normalised to km |
| charging_status | TEXT NULL | raw API value |
| minutes_to_full | INTEGER NULL | remaining charge time |
| climate_on | INTEGER NULL | 0/1 |
| climate_target_c | REAL NULL | target temperature |
| locked | INTEGER NULL | 0/1 overall |
| open_doors | TEXT NULL | JSON array of door names |
| open_windows | TEXT NULL | JSON array of window names |
| latitude | REAL NULL | |
| longitude | REAL NULL | |
| location_name | TEXT NULL | |
| raw_json | TEXT NULL | trimmed raw payload for forensics |

Indexes: `(vin, captured_utc)`, `(captured_utc)` for retention deletes.

### trips

| Column | Type | Notes |
|--------|------|-------|
| trip_id | TEXT PRIMARY KEY | API trip id (idempotent upsert) |
| vin | TEXT | |
| started_utc | TEXT | |
| ended_utc | TEXT | |
| distance_km | REAL | |
| duration_minutes | INTEGER | |
| avg_speed_kmh | REAL NULL | derived when absent |
| max_speed_kmh | REAL NULL | |
| fuel_consumed_l | REAL NULL | |
| start_lat / start_lon | REAL NULL | |
| end_lat / end_lon | REAL NULL | |
| route_json | TEXT NULL | route points for map links |
| synced_utc | TEXT | |

Indexes: `(vin, started_utc)`.

### sync_runs

| Column | Type | Notes |
|--------|------|-------|
| id | TEXT PRIMARY KEY | |
| kind | TEXT | `status`, `trips`, `command` |
| vin | TEXT NULL | command target |
| started_utc | TEXT | |
| finished_utc | TEXT NULL | |
| outcome | TEXT | `success`, `failed`, `skipped` |
| message | TEXT NULL | error summary, never credentials |

Index: `(started_utc)`; retention 30 days.

### app_settings

| Column | Type | Notes |
|--------|------|-------|
| key | TEXT PRIMARY KEY | `poll.interval.minutes`, `units`, `retention.days`, `last.trip.sync` |
| value | TEXT | |
| updated_utc | TEXT | |

## Retention

- `vehicle_snapshots`: delete rows older than `retention.days` (default 365) during the daily cycle.
- `sync_runs`: keep 30 days.
- `trips`: kept forever (small, valuable history).

## Mapping rules (SnapshotMapper)

- `RangeValue.value` may be `string`, `double` or `long` → parse via `Convert.ToDouble` with a unit
  normaliser (`mi` → km × 1.609344, `km` unchanged).
- `chargingStatus` strings are stored raw; the UI translates (`CHARGING`, `NOT_CHARGING`,
  `CHARGE_COMPLETE`, `PLUGGED_IN`).
- `DoorState.lockStatus`/`openStatus` values of `CLOSED`/`OPEN`/`LOCKED`/`UNLOCKED` map to booleans;
  unknown values become `NULL` rather than `false`.
- A snapshot is only written when at least one of battery, fuel, range, odometer or coordinates is
  present; otherwise the cycle is recorded as `skipped`.

## Identity

`SnapshotId.New()` produces a sortable 26-character Crockford base32 id (timestamp + randomness),
mirroring ULID semantics without taking a dependency.
