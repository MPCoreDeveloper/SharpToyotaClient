using SharpCoreDB.Interfaces;

namespace SharpToyotaClient.Dashboard.Data;

/// <summary>
/// The SharpCoreDB schema for the dashboard. Every statement is idempotent
/// (<c>IF NOT EXISTS</c>), so applying it on every start is safe and doubles as a migration step when
/// new columns are appended to the table definitions in a later release.
/// </summary>
/// <remarks>
/// The dashboard opens a single-file <c>.scdb</c> database. SharpCoreDB persists these
/// <c>CREATE INDEX</c> statements in the catalogue but builds no physical index on that layout
/// (see <c>docs/storage/SINGLE_FILE_SQL_LIMITATIONS.md</c> in the SharpCoreDB repository), so the
/// indexes below neither speed up reads nor cost writes — they document intent for a future move to
/// the directory layout. Every query in this project is written to stay bounded without them.
/// </remarks>
public static class DashboardSchema
{
    /// <summary>The statements that make up the schema, in dependency order.</summary>
    public static readonly string[] Statements =
    [
        """
        CREATE TABLE IF NOT EXISTS vehicles (
            vin TEXT PRIMARY KEY,
            nickname TEXT NULL,
            model TEXT NULL,
            year INTEGER NULL,
            is_electric INTEGER,
            supports_climate INTEGER,
            supports_remote_lock INTEGER,
            first_seen_utc TEXT,
            last_seen_utc TEXT
        )
        """,
        """
        CREATE TABLE IF NOT EXISTS vehicle_snapshots (
            id TEXT PRIMARY KEY,
            vin TEXT,
            captured_utc TEXT,
            stored_utc TEXT,
            source TEXT,
            battery_level INTEGER NULL,
            fuel_level INTEGER NULL,
            ev_range_km REAL NULL,
            fuel_range_km REAL NULL,
            odometer_km REAL NULL,
            charging_status TEXT NULL,
            minutes_to_full INTEGER NULL,
            climate_on INTEGER NULL,
            climate_target_c REAL NULL,
            locked INTEGER NULL,
            open_doors TEXT NULL,
            open_windows TEXT NULL,
            latitude REAL NULL,
            longitude REAL NULL,
            location_name TEXT NULL,
            raw_json TEXT NULL
        )
        """,
        "CREATE INDEX IF NOT EXISTS ix_snapshots_vin_time ON vehicle_snapshots (vin, captured_utc)",
        "CREATE INDEX IF NOT EXISTS ix_snapshots_time ON vehicle_snapshots (captured_utc)",
        """
        CREATE TABLE IF NOT EXISTS trips (
            trip_id TEXT PRIMARY KEY,
            vin TEXT,
            started_utc TEXT,
            ended_utc TEXT NULL,
            distance_km REAL,
            duration_minutes INTEGER,
            avg_speed_kmh REAL NULL,
            max_speed_kmh REAL NULL,
            fuel_consumed_l REAL NULL,
            start_lat REAL NULL,
            start_lon REAL NULL,
            end_lat REAL NULL,
            end_lon REAL NULL,
            route_json TEXT NULL,
            synced_utc TEXT
        )
        """,
        "CREATE INDEX IF NOT EXISTS ix_trips_vin_time ON trips (vin, started_utc)",
        """
        CREATE TABLE IF NOT EXISTS sync_runs (
            id TEXT PRIMARY KEY,
            kind TEXT,
            vin TEXT NULL,
            started_utc TEXT,
            finished_utc TEXT NULL,
            outcome TEXT,
            message TEXT NULL
        )
        """,
        "CREATE INDEX IF NOT EXISTS ix_sync_runs_time ON sync_runs (started_utc)",
        """
        CREATE TABLE IF NOT EXISTS app_settings (
            key TEXT PRIMARY KEY,
            value TEXT,
            updated_utc TEXT
        )
        """,
        """
        CREATE TABLE IF NOT EXISTS app_secrets (
            key TEXT PRIMARY KEY,
            value TEXT,
            updated_utc TEXT
        )
        """,
        // --- EV energy accounting -------------------------------------------------
        // Charging sessions are derived from snapshots (Toyota does not expose charge sessions) and
        // recomputed on every sync cycle, so they can safely be replaced.
        """
        CREATE TABLE IF NOT EXISTS energy_sessions (
            id TEXT PRIMARY KEY,
            vin TEXT,
            started_utc TEXT,
            ended_utc TEXT NULL,
            start_soc INTEGER NULL,
            end_soc INTEGER NULL,
            start_odometer_km REAL NULL,
            end_odometer_km REAL NULL,
            duration_minutes INTEGER,
            battery_kwh REAL,
            metered_kwh REAL NULL,
            meter_source TEXT,
            loss_kwh REAL NULL,
            efficiency_pct REAL NULL,
            avg_power_kw REAL NULL,
            peak_power_kw REAL NULL,
            power_type TEXT,
            cost REAL NULL,
            price_per_kwh REAL NULL,
            complete INTEGER,
            updated_utc TEXT
        )
        """,
        "CREATE INDEX IF NOT EXISTS ix_energy_sessions_vin_time ON energy_sessions (vin, started_utc)",
        // A manual meter reading per session survives session recomputation.
        """
        CREATE TABLE IF NOT EXISTS energy_session_overrides (
            session_id TEXT PRIMARY KEY,
            vin TEXT,
            meter_kwh REAL,
            note TEXT NULL,
            updated_utc TEXT
        )
        """,
        "CREATE INDEX IF NOT EXISTS ix_session_overrides_vin ON energy_session_overrides (vin)",
        // Energy per trip, derived from the state-of-charge drop between snapshots.
        """
        CREATE TABLE IF NOT EXISTS trip_energy (
            trip_id TEXT PRIMARY KEY,
            vin TEXT,
            started_utc TEXT,
            distance_km REAL,
            energy_kwh REAL,
            kwh_per_100km REAL NULL,
            start_soc INTEGER NULL,
            end_soc INTEGER NULL,
            method TEXT,
            updated_utc TEXT
        )
        """,
        "CREATE INDEX IF NOT EXISTS ix_trip_energy_vin_time ON trip_energy (vin, started_utc)",
        // Cumulative kWh readings from an external charger/wallbox (MQTT input or API).
        """
        CREATE TABLE IF NOT EXISTS meter_readings (
            id TEXT PRIMARY KEY,
            vin TEXT,
            source TEXT,
            kwh REAL,
            reported_utc TEXT
        )
        """,
        "CREATE INDEX IF NOT EXISTS ix_meter_readings_vin_time ON meter_readings (vin, reported_utc)",
        // Ambient temperature readings used for the temperature/efficiency analysis.
        """
        CREATE TABLE IF NOT EXISTS ambient_temperatures (
            id TEXT PRIMARY KEY,
            vin TEXT,
            temp_c REAL,
            reported_utc TEXT
        )
        """,
        "CREATE INDEX IF NOT EXISTS ix_ambient_vin_time ON ambient_temperatures (vin, reported_utc)",
        // Historical weather per trip, backfilled from the Open-Meteo historical forecast API. It feeds
        // the self-calibrating route model (phase 4 of spec 003): one row per trip, never rewritten.
        """
        CREATE TABLE IF NOT EXISTS trip_weather (
            trip_id TEXT PRIMARY KEY,
            vin TEXT,
            temp_c REAL,
            wind_kmh REAL,
            wind_from_deg REAL,
            fetched_utc TEXT
        )
        """,
        "CREATE INDEX IF NOT EXISTS ix_trip_weather_vin ON trip_weather (vin)",
        // Trip feature vectors for SharpCoreDB's vector engine (similar trips). The 13 dimensions come
        // from the car's own data, so no external embedding model is involved. SharpCoreDB 2.3.22 reads
        // the declared dimension on an empty table and keeps the live index in step with writes, so the
        // HNSW index can be declared here on every start instead of after the first batch of vectors.
        """
        CREATE TABLE IF NOT EXISTS trip_vectors (
            trip_id TEXT PRIMARY KEY,
            vin TEXT,
            embedding VECTOR(13),
            features_json TEXT,
            computed_utc TEXT
        )
        """,
        $"CREATE VECTOR INDEX IF NOT EXISTS {TripVectorRepository.VectorIndexName} ON trip_vectors (embedding) USING HNSW",
    ];

    /// <summary>Applies every statement to <paramref name="database"/>.</summary>
    public static void Apply(IDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        foreach (var statement in Statements)
        {
            database.ExecuteSQL(statement);
        }

        // SharpCoreDB loads a single-file table's cache lazily on the first read. When that first read
        // happens inside Blazor's renderer synchronization context the loader can deadlock on its own
        // continuation. Reading every derived table once here (at startup, outside any UI context)
        // warms the cache so later page reads stay synchronous and safe.
        foreach (var table in WarmupTables)
        {
            database.ExecuteQuery($"SELECT COUNT(*) AS total FROM {table}");
        }
    }

    private static readonly string[] WarmupTables =
    [
        "vehicles",
        "vehicle_snapshots",
        "trips",
        "sync_runs",
        "app_settings",
        "app_secrets",
        "energy_sessions",
        "energy_session_overrides",
        "trip_energy",
        "meter_readings",
        "ambient_temperatures",
        "trip_weather",
        "trip_vectors",
    ];
}
