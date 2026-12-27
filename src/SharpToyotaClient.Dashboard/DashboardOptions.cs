namespace SharpToyotaClient.Dashboard;

/// <summary>
/// Runtime configuration for the dashboard, bound from the <c>Dashboard</c> configuration section
/// and the <c>DASHBOARD_*</c> environment variables used by the container and the Home Assistant add-on.
/// </summary>
public sealed class DashboardOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "Dashboard";

    /// <summary>Directory that holds the encrypted database and the Toyota token cache.</summary>
    public string DataDirectory { get; set; } = DefaultDataDirectory();

    /// <summary>File name of the encrypted SharpCoreDB database inside <see cref="DataDirectory"/>.</summary>
    public string DatabaseFileName { get; set; } = "toyotaclient.scdb";

    /// <summary>
    /// Master password of the database, usually supplied through <c>SHARPCOREDB_PASSWORD</c> or the
    /// add-on option <c>database_password</c>. When it is empty the app falls back to
    /// <see cref="MasterKeyPath"/>, generates a key file on first start, or asks for it in the UI
    /// (locked mode) when a database already exists.
    /// </summary>
    public string DatabasePassword { get; set; } = string.Empty;

    /// <summary>File name of the key file that may hold a generated/remembered master password.</summary>
    public string MasterKeyFileName { get; set; } = "master.key";

    /// <summary>Allow generating a random master password into the key file on first start.</summary>
    public bool AllowGeneratedMasterKey { get; set; } = true;

    /// <summary>Background polling interval in minutes (minimum 1).</summary>
    public int SyncIntervalMinutes { get; set; } = 5;

    /// <summary>How many days of trips are requested from the Toyota API during a trip sync.</summary>
    public int TripLookbackDays { get; set; } = 30;

    /// <summary>How long snapshots are kept before the retention job prunes them.</summary>
    public int SnapshotRetentionDays { get; set; } = 365;

    /// <summary>
    /// Enables lock/unlock and climate commands. Off by default because those commands physically
    /// operate the vehicle.
    /// </summary>
    public bool EnableRemoteCommands { get; set; }

    /// <summary>Optional password for the dashboard UI; when empty the UI runs without a login.</summary>
    public string DashboardPassword { get; set; } = string.Empty;

    /// <summary>Maximum number of trips returned by one query.</summary>
    public int MaxTripsPerQuery { get; set; } = 500;

    /// <summary>
    /// Service interval in kilometres used by the service reminder on the statistics page.
    /// The reminder estimates the next service from the odometer trend.
    /// </summary>
    public int ServiceIntervalKm { get; set; } = 15_000;

    /// <summary>
    /// Loads OpenStreetMap raster tiles under the trip track. The browser requests them from
    /// <c>tile.openstreetmap.org</c>, which reveals the trip's approximate area to OSM; set
    /// <c>MAP_TILES=false</c> to keep the dashboard fully self-contained (tile-less SVG track).
    /// </summary>
    public bool MapTiles { get; set; } = true;

    /// <summary>
    /// Usable (net) battery capacity of the EV in kWh. Toyota reports state of charge in percent only,
    /// so every kWh figure in the dashboard is derived from this value. Override it per vehicle in
    /// Settings; the default is a safe middle ground for a modern compact SUV.
    /// </summary>
    public double DefaultBatteryCapacityKwh { get; set; } = 64.0;

    /// <summary>Electricity price in euro per kWh used for cost estimates.</summary>
    public double ElectricityPricePerKwh { get; set; } = 0.30;

    /// <summary>Charging efficiency of AC charging in percent (grid → battery).</summary>
    public double AcEfficiencyPercent { get; set; } = 88.0;

    /// <summary>Charging efficiency of DC fast charging in percent (charger → battery).</summary>
    public double DcEfficiencyPercent { get; set; } = 95.0;

    /// <summary>How many days of history the energy analysis loads per vehicle.</summary>
    public int EnergyLookbackDays { get; set; } = 90;

    /// <summary>
    /// Provider that supplies the outside air temperature for the temperature buckets.
    /// </summary>
    /// <remarks>
    /// <c>off</c> (default) keeps the dashboard fully passive: temperatures only arrive through MQTT
    /// or the JSON API. <c>open-meteo</c> adds a free provider that needs no API key or account.
    /// An unknown value is reported once at startup and keeps the probe idle.
    /// </remarks>
    public string WeatherProvider { get; set; } = "off";

    /// <summary>Optional fixed latitude for the weather lookup instead of the vehicle's last position.</summary>
    public double? WeatherLatitude { get; set; }

    /// <summary>Optional fixed longitude for the weather lookup instead of the vehicle's last position.</summary>
    public double? WeatherLongitude { get; set; }

    /// <summary>
    /// Minutes between two weather lookups for one vehicle. Also the age at which your own MQTT/API
    /// temperature is considered stale enough to be replaced by a weather reading.
    /// </summary>
    public int WeatherCacheMinutes { get; set; } = 30;

    /// <summary>Optional base URL of the weather endpoint (self-hosted Open-Meteo or a proxy).</summary>
    public string WeatherBaseUrl { get; set; } = string.Empty;

    /// <summary>Full path of the database file.</summary>
    public string DatabasePath => Path.Combine(DataDirectory, DatabaseFileName);

    /// <summary>Full path of the master-key file.</summary>
    public string MasterKeyPath => Path.Combine(DataDirectory, MasterKeyFileName);

    /// <summary>True when a dashboard password is configured.</summary>
    public bool RequiresLogin => !string.IsNullOrWhiteSpace(DashboardPassword);

    private static string DefaultDataDirectory()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("DASHBOARD_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            return fromEnvironment;
        }

        return Path.Combine(AppContext.BaseDirectory, "data");
    }
}
