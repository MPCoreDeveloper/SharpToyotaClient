namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>
/// Configuration of the route planner, bound from the <c>Planning</c> section and the
/// <c>PLANNING_*</c> environment variables (the same names work as Home Assistant app options).
/// </summary>
public sealed class PlanningOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "Planning";

    /// <summary>Routing provider: <c>brouter</c> (default), <c>openrouteservice</c> or <c>off</c>.</summary>
    public string Provider { get; set; } = PlanningProviders.BRouter;

    /// <summary>Overrides the provider host, e.g. a self-hosted BRouter.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>Provider profile; empty means the provider default.</summary>
    public string Profile { get; set; } = string.Empty;

    /// <summary>API key for OpenRouteService; ignored by keyless providers.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Default arrival reserve in percent when the request does not set one.</summary>
    public double ReserveSocPercent { get; set; } = 10;

    /// <summary>Vehicle mass used for the climb term, in kilograms.</summary>
    public double MassKg { get; set; } = 1950;

    /// <summary>Drag area (Cd·A) used for the wind term, in square metres.</summary>
    public double Cda { get; set; } = 0.75;

    /// <summary>Always-on auxiliary power (12 V, electronics), in kilowatts.</summary>
    public double AuxKw { get; set; } = 0.35;

    /// <summary>Climate control power while it runs, in kilowatts.</summary>
    public double ClimateKw { get; set; } = 1.0;

    /// <summary>Route cache lifetime in minutes.</summary>
    public int CacheMinutes { get; set; } = 10;

    /// <summary>Base URL of the weather forecast service (Open-Meteo); empty uses the public host.</summary>
    public string WeatherBaseUrl { get; set; } = string.Empty;

    /// <summary>How many days of hourly forecast exist; plans beyond it skip the weather.</summary>
    public int WeatherHorizonDays { get; set; } = 16;

    /// <summary>Minimum DC power for a long-trip charging stop (phase 2), in kilowatts.</summary>
    public double MinDcKw { get; set; } = 50;

    /// <summary>Largest lateral distance from the route for a charging stop, in km.</summary>
    public double ChargerCorridorKm { get; set; } = 3;

    /// <summary>Whether OpenStreetMap (Overpass) is used as a keyless charging-station source.</summary>
    public bool UseOsmChargers { get; set; } = true;

    /// <summary>Overpass endpoint; point this at your own instance to avoid the public one.</summary>
    public string OverpassUrl { get; set; } = "https://overpass-api.de/api/interpreter";

    /// <summary>Open Charge Map API base URL.</summary>
    public string OpenChargeMapUrl { get; set; } = "https://api.openchargemap.io";

    /// <summary>Open Charge Map API key; empty disables that source.</summary>
    public string OpenChargeMapKey { get; set; } = string.Empty;

    /// <summary>Use the fitted per-vehicle route model when one is available (phase 4).</summary>
    public bool UseCalibration { get; set; } = true;

    /// <summary>Base URL of the historical weather API; empty uses the public Open-Meteo host.</summary>
    public string HistoricalWeatherBaseUrl { get; set; } = string.Empty;

    /// <summary>Profile that must be used for the configured provider.</summary>
    /// <param name="providerKey">Canonical provider key.</param>
    public string ProfileFor(string providerKey) =>
        string.IsNullOrWhiteSpace(Profile)
            ? PlanningProviders.All.FirstOrDefault(info => info.Key == providerKey)?.DefaultProfile ?? "car-eco"
            : Profile.Trim();

    /// <summary>The effective provider key, or <see langword="null"/> when the planner is disabled.</summary>
    public string? ActiveProvider => PlanningProviders.Normalize(Provider);
}
