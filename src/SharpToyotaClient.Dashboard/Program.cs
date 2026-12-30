using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Localization;
using SafeWebCore.Extensions;
using SafeWebCore.Presets;
using SharpToyotaClient.Dashboard;
using SharpToyotaClient.Dashboard.Components;
using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Endpoints;
using SharpToyotaClient.Dashboard.Security;
using SharpToyotaClient.Dashboard.Services;
using SharpToyotaClient.Dashboard.Services.HomeAssistant;
using SharpToyotaClient.Dashboard.Services.Planning;
using SharpToyotaClient.Dashboard.Services.Weather;
using SharpCoreDB;
using SharpCoreDB.VectorSearch;
using SharpToyotaClient.Extensions;

var builder = WebApplication.CreateBuilder(args);

// Container health probe (`docker HEALTHCHECK` / Home Assistant): no web host, just one request.
if (args is ["--healthcheck"])
{
    return await HealthCheckAsync();
}

var addOnOptions = AddOnOptions.Load();

// English is the fallback. A cookie wins over Accept-Language; the language picker writes that cookie.
builder.Services.AddDashboardLocalization();

// Toyota client (library from this repository): credentials come from the environment
// in containers: TOYOTA_USERNAME / TOYOTA_PASSWORD.
builder.Services.AddToyotaClient(options =>
{
    options.Username = FirstNonEmpty(
        Environment.GetEnvironmentVariable("TOYOTA_USERNAME"),
        addOnOptions.ToyotaUsername,
        builder.Configuration["ToyotaClient:Username"]);
    options.Password = FirstNonEmpty(
        Environment.GetEnvironmentVariable("TOYOTA_PASSWORD"),
        addOnOptions.ToyotaPassword,
        builder.Configuration["ToyotaClient:Password"]);
    options.TimeoutSeconds = ParseInt(
        Environment.GetEnvironmentVariable("TOYOTA_TIMEOUT_SECONDS"),
        builder.Configuration.GetValue("ToyotaClient:TimeoutSeconds", 60));
    options.TokenCacheFilename = "toyota-tokens.json";
    options.UseTokenCaching = true;
});

// Dashboard options: configuration section + container environment overrides.
builder.Services.AddOptions<DashboardOptions>()
    .Bind(builder.Configuration.GetSection(DashboardOptions.SectionName))
    .PostConfigure(options =>
    {
        options.DataDirectory = FirstNonEmpty(
            Environment.GetEnvironmentVariable("DASHBOARD_DATA_DIR"),
            options.DataDirectory);
        options.DatabasePassword = FirstNonEmpty(
            Environment.GetEnvironmentVariable("SHARPCOREDB_PASSWORD"),
            addOnOptions.DatabasePassword,
            options.DatabasePassword);
        options.DashboardPassword = FirstNonEmpty(
            Environment.GetEnvironmentVariable("DASHBOARD_PASSWORD"),
            addOnOptions.DashboardPassword,
            options.DashboardPassword);
        options.EnableRemoteCommands = ParseBool(
            Environment.GetEnvironmentVariable("ENABLE_REMOTE_COMMANDS"),
            addOnOptions.EnableRemoteCommands ?? options.EnableRemoteCommands);
        options.SyncIntervalMinutes = ParseInt(
            Environment.GetEnvironmentVariable("SYNC_INTERVAL_MINUTES"),
            addOnOptions.SyncIntervalMinutes ?? options.SyncIntervalMinutes);
        options.TripLookbackDays = ParseInt(
            Environment.GetEnvironmentVariable("TRIP_LOOKBACK_DAYS"),
            addOnOptions.TripLookbackDays ?? options.TripLookbackDays);
        options.SnapshotRetentionDays = ParseInt(
            Environment.GetEnvironmentVariable("SNAPSHOT_RETENTION_DAYS"),
            addOnOptions.SnapshotRetentionDays ?? options.SnapshotRetentionDays);
        options.ServiceIntervalKm = ParseInt(
            Environment.GetEnvironmentVariable("SERVICE_INTERVAL_KM"),
            addOnOptions.ServiceIntervalKm ?? options.ServiceIntervalKm);
        options.MapTiles = ParseBool(
            Environment.GetEnvironmentVariable("MAP_TILES"),
            options.MapTiles);
        options.DefaultBatteryCapacityKwh = ParseDouble(
            Environment.GetEnvironmentVariable("EV_BATTERY_CAPACITY_KWH"),
            addOnOptions.BatteryCapacityKwh ?? options.DefaultBatteryCapacityKwh);
        options.ElectricityPricePerKwh = ParseDouble(
            Environment.GetEnvironmentVariable("ELECTRICITY_PRICE_PER_KWH"),
            addOnOptions.ElectricityPricePerKwh ?? options.ElectricityPricePerKwh);
        options.AcEfficiencyPercent = ParseDouble(
            Environment.GetEnvironmentVariable("EV_AC_EFFICIENCY"),
            addOnOptions.AcEfficiencyPercent ?? options.AcEfficiencyPercent);
        options.DcEfficiencyPercent = ParseDouble(
            Environment.GetEnvironmentVariable("EV_DC_EFFICIENCY"),
            addOnOptions.DcEfficiencyPercent ?? options.DcEfficiencyPercent);
        options.EnergyLookbackDays = ParseInt(
            Environment.GetEnvironmentVariable("ENERGY_LOOKBACK_DAYS"),
            addOnOptions.EnergyLookbackDays ?? options.EnergyLookbackDays);
        options.WeatherProvider = FirstNonEmpty(
            Environment.GetEnvironmentVariable("WEATHER_PROVIDER"),
            addOnOptions.WeatherProvider,
            options.WeatherProvider) ?? WeatherProviders.Off;
        options.WeatherLatitude = ParseNullableDouble(
            Environment.GetEnvironmentVariable("WEATHER_LATITUDE"),
            addOnOptions.WeatherLatitude ?? options.WeatherLatitude);
        options.WeatherLongitude = ParseNullableDouble(
            Environment.GetEnvironmentVariable("WEATHER_LONGITUDE"),
            addOnOptions.WeatherLongitude ?? options.WeatherLongitude);
        options.WeatherCacheMinutes = ParseInt(
            Environment.GetEnvironmentVariable("WEATHER_CACHE_MINUTES"),
            addOnOptions.WeatherCacheMinutes ?? options.WeatherCacheMinutes);
        options.WeatherBaseUrl = FirstNonEmpty(
            Environment.GetEnvironmentVariable("WEATHER_BASE_URL"),
            options.WeatherBaseUrl) ?? string.Empty;
    })
    .ValidateOnStart();

// Route planner: keyless BRouter by default, OpenRouteService with a key, off when configured so.
builder.Services.AddOptions<PlanningOptions>()
    .Bind(builder.Configuration.GetSection(PlanningOptions.SectionName))
    .PostConfigure(options =>
    {
        options.Provider = FirstNonEmpty(
            Environment.GetEnvironmentVariable("PLANNING_PROVIDER"),
            options.Provider) ?? PlanningProviders.BRouter;
        options.BaseUrl = FirstNonEmpty(
            Environment.GetEnvironmentVariable("PLANNING_BASE_URL"),
            options.BaseUrl) ?? string.Empty;
        options.Profile = FirstNonEmpty(
            Environment.GetEnvironmentVariable("PLANNING_PROFILE"),
            options.Profile) ?? string.Empty;
        options.ApiKey = FirstNonEmpty(
            Environment.GetEnvironmentVariable("ROUTING_API_KEY"),
            options.ApiKey) ?? string.Empty;
        options.ReserveSocPercent = ParseNullableDouble(
            Environment.GetEnvironmentVariable("PLANNING_RESERVE_SOC"),
            options.ReserveSocPercent) ?? options.ReserveSocPercent;
        options.MassKg = ParseNullableDouble(
            Environment.GetEnvironmentVariable("PLANNING_MASS_KG"),
            options.MassKg) ?? options.MassKg;
        options.Cda = ParseNullableDouble(
            Environment.GetEnvironmentVariable("PLANNING_CDA"),
            options.Cda) ?? options.Cda;
        options.CacheMinutes = ParseInt(
            Environment.GetEnvironmentVariable("PLANNING_CACHE_MINUTES"),
            options.CacheMinutes);
        options.MinDcKw = ParseNullableDouble(
            Environment.GetEnvironmentVariable("PLANNING_MIN_DC_KW"),
            options.MinDcKw) ?? options.MinDcKw;
        options.ChargerCorridorKm = ParseNullableDouble(
            Environment.GetEnvironmentVariable("PLANNING_CORRIDOR_KM"),
            options.ChargerCorridorKm) ?? options.ChargerCorridorKm;
        options.UseOsmChargers = ParseBool(
            Environment.GetEnvironmentVariable("PLANNING_OSM_CHARGERS"),
            options.UseOsmChargers);
        options.OverpassUrl = FirstNonEmpty(
            Environment.GetEnvironmentVariable("PLANNING_OVERPASS_URL"),
            options.OverpassUrl) ?? options.OverpassUrl;
        options.OpenChargeMapKey = FirstNonEmpty(
            Environment.GetEnvironmentVariable("OPENCHARGEMAP_API_KEY"),
            options.OpenChargeMapKey) ?? string.Empty;
        options.OpenChargeMapUrl = FirstNonEmpty(
            Environment.GetEnvironmentVariable("PLANNING_OCM_URL"),
            options.OpenChargeMapUrl) ?? options.OpenChargeMapUrl;
        options.UseCalibration = ParseBool(
            Environment.GetEnvironmentVariable("PLANNING_USE_CALIBRATION"),
            options.UseCalibration);
        options.HistoricalWeatherBaseUrl = FirstNonEmpty(
            Environment.GetEnvironmentVariable("PLANNING_HISTORY_URL"),
            options.HistoricalWeatherBaseUrl) ?? string.Empty;
        options.WeatherBaseUrl = FirstNonEmpty(
            Environment.GetEnvironmentVariable("WEATHER_BASE_URL"),
            options.WeatherBaseUrl) ?? string.Empty;
    })
    .ValidateOnStart();

builder.Services.AddOptions<MqttOptions>()
    .Bind(builder.Configuration.GetSection(MqttOptions.SectionName))
    .PostConfigure(options =>
    {
        options.Host = FirstNonEmpty(
            Environment.GetEnvironmentVariable("HOMEASSISTANT__MQTT__HOST"),
            addOnOptions.MqttHost,
            options.Host);
        options.Port = ParseInt(
            Environment.GetEnvironmentVariable("HOMEASSISTANT__MQTT__PORT"),
            addOnOptions.MqttPort ?? options.Port);
        options.Username = FirstNonEmpty(
            Environment.GetEnvironmentVariable("HOMEASSISTANT__MQTT__USERNAME"),
            addOnOptions.MqttUsername,
            options.Username);
        options.Password = FirstNonEmpty(
            Environment.GetEnvironmentVariable("HOMEASSISTANT__MQTT__PASSWORD"),
            addOnOptions.MqttPassword,
            options.Password);
        options.DiscoveryPrefix = FirstNonEmpty(
            Environment.GetEnvironmentVariable("HOMEASSISTANT__MQTT__DISCOVERY_PREFIX"),
            addOnOptions.MqttDiscoveryPrefix,
            options.DiscoveryPrefix);
    });

// Persistence (SharpCoreDB) and application services.
builder.Services.AddSharpCoreDB();
// SharpCoreDB vector engine: VECTOR(n) columns, vec_distance_* SQL functions and the HNSW index
// optimizer. Without this the trip_vectors table cannot store an embedding or rank similarities.
builder.Services.AddVectorSupport();
builder.Services.AddSingleton<DashboardDatabase>();
builder.Services.AddSingleton<VehicleRepository>();
builder.Services.AddSingleton<SnapshotRepository>();
builder.Services.AddSingleton<TripRepository>();
builder.Services.AddSingleton<TripVectorRepository>();
builder.Services.AddSingleton<SyncRunRepository>();
builder.Services.AddSingleton<SettingsRepository>();
builder.Services.AddSingleton<SecretRepository>();
builder.Services.AddSingleton<SecretStore>();
builder.Services.AddSingleton<CredentialStore>();
builder.Services.AddSingleton<MqttSettingsProvider>();
builder.Services.AddSingleton<EnergyRepository>();
builder.Services.AddSingleton<EvSettingsProvider>();
builder.Services.AddSingleton<EvAnalyticsService>();
builder.Services.AddSingleton<ToyotaSession>();
builder.Services.AddSingleton<SyncCoordinator>();
builder.Services.AddSingleton<VehicleCommandService>();
builder.Services.AddSingleton<RefreshThrottle>();
builder.Services.AddSingleton<MqttConnection>();

// Ambient temperature: four providers, Open-Meteo selected by default in Settings. The probe resolves
// the configured one through the registry, so switching providers needs no restart.
var weatherTimeout = TimeSpan.FromSeconds(10);
builder.Services.AddSingleton<WeatherSettingsProvider>();
builder.Services.AddSingleton<OpenMeteoWeatherClient>(services => new OpenMeteoWeatherClient(
    new HttpClient { Timeout = weatherTimeout },
    services.GetService<ILogger<OpenMeteoWeatherClient>>(),
    services.GetRequiredService<IOptions<DashboardOptions>>().Value.WeatherBaseUrl));
builder.Services.AddSingleton<BrightSkyWeatherClient>(services => new BrightSkyWeatherClient(
    new HttpClient { Timeout = weatherTimeout },
    services.GetService<ILogger<BrightSkyWeatherClient>>()));
builder.Services.AddSingleton<KnmiWeatherClient>(services => new KnmiWeatherClient(
    new HttpClient { Timeout = weatherTimeout },
    services.GetRequiredService<WeatherSettingsProvider>(),
    services.GetService<ILogger<KnmiWeatherClient>>()));
builder.Services.AddSingleton<MetNoWeatherClient>(services => new MetNoWeatherClient(
    new HttpClient { Timeout = weatherTimeout },
    services.GetService<ILogger<MetNoWeatherClient>>()));
builder.Services.AddSingleton<OpenWeatherMapWeatherClient>(services => new OpenWeatherMapWeatherClient(
    new HttpClient { Timeout = weatherTimeout },
    services.GetRequiredService<WeatherSettingsProvider>(),
    services.GetService<ILogger<OpenWeatherMapWeatherClient>>()));
builder.Services.AddSingleton<IAmbientWeatherClient>(services => services.GetRequiredService<OpenMeteoWeatherClient>());
builder.Services.AddSingleton<IAmbientWeatherClient>(services => services.GetRequiredService<BrightSkyWeatherClient>());
builder.Services.AddSingleton<IAmbientWeatherClient>(services => services.GetRequiredService<KnmiWeatherClient>());
builder.Services.AddSingleton<IAmbientWeatherClient>(services => services.GetRequiredService<MetNoWeatherClient>());
builder.Services.AddSingleton<IAmbientWeatherClient>(services => services.GetRequiredService<OpenWeatherMapWeatherClient>());
builder.Services.AddSingleton<AmbientWeatherRegistry>();

// Route planner: one HttpClient per provider, an in-memory route cache and the forecast along the route.
var routingTimeout = TimeSpan.FromSeconds(20);
builder.Services.AddSingleton<IRouteProvider>(services => new BRouterRouteProvider(
    new HttpClient { Timeout = routingTimeout },
    services.GetRequiredService<IOptions<PlanningOptions>>(),
    services.GetService<ILogger<BRouterRouteProvider>>()));
builder.Services.AddSingleton<IRouteProvider>(services => new OpenRouteServiceProvider(
    new HttpClient { Timeout = routingTimeout },
    services.GetRequiredService<IOptions<PlanningOptions>>(),
    services.GetService<ILogger<OpenRouteServiceProvider>>()));
builder.Services.AddSingleton<RoutingProviderRegistry>();
builder.Services.AddSingleton<IRouteWeatherSource>(services => new OpenMeteoRouteWeather(
    new HttpClient { Timeout = TimeSpan.FromSeconds(15) },
    services.GetRequiredService<IOptions<PlanningOptions>>(),
    services.GetService<ILogger<OpenMeteoRouteWeather>>()));
builder.Services.AddSingleton<RoutePlannerService>();
builder.Services.AddSingleton<TripSimilarityService>();

// Charging stations: OSM/Overpass needs no key and is on by default; Open Charge Map adds structured
// connectors when its free key is configured. The composite merges both.
var chargerTimeout = TimeSpan.FromSeconds(30);
builder.Services.AddSingleton(services => new OverpassChargePointSource(
    CreateHttpClient(
        chargerTimeout,
        "SharpToyotaDashboard route planner (github.com/MPCoreDeveloper/SharpToyotaClient)"),
    services.GetRequiredService<IOptions<PlanningOptions>>(),
    services.GetService<ILogger<OverpassChargePointSource>>()));
builder.Services.AddSingleton(services => new OpenChargeMapSource(
    CreateHttpClient(chargerTimeout),
    services.GetRequiredService<IOptions<PlanningOptions>>(),
    services.GetService<ILogger<OpenChargeMapSource>>()));
builder.Services.AddSingleton<IChargePointSource>(services => new CompositeChargePointSource(
    [
        services.GetRequiredService<OverpassChargePointSource>(),
        services.GetRequiredService<OpenChargeMapSource>(),
    ],
    services.GetService<ILogger<CompositeChargePointSource>>()));

// Self-calibration (phase 4): historical trip weather, the least-squares fit and the stored model.
builder.Services.AddSingleton<TripWeatherRepository>();
builder.Services.AddSingleton(services => new HistoricalWeatherBackfill(
    CreateHttpClient(
        TimeSpan.FromSeconds(20),
        "SharpToyotaDashboard calibration (github.com/MPCoreDeveloper/SharpToyotaClient)"),
    services.GetRequiredService<TripRepository>(),
    services.GetRequiredService<TripWeatherRepository>(),
    services.GetRequiredService<IOptions<PlanningOptions>>(),
    services.GetRequiredService<ILogger<HistoricalWeatherBackfill>>()));
builder.Services.AddSingleton<RouteCalibrationService>();

builder.Services.AddHostedService<VehicleSyncService>();
builder.Services.AddHostedService<HomeAssistantPublisher>();
builder.Services.AddHostedService<WeatherProbe>();

// Blazor + optional cookie login + SafeWebCore A+ headers for Blazor/WebSocket apps.
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddHttpContextAccessor();
builder.Services.AddDashboardAuthentication();

// SafeWebCore: the Blazor/WebSocket preset (A+ headers, nonce-based CSP, SignalR-friendly
// connect-src). Three deliberate relaxations:
//  - Trusted Types are disabled: Blazor's client library is not Trusted-Types compliant yet.
//  - base-uri is 'self' because the Blazor host emits a <base href="/"> element.
//  - img-src allows the OpenStreetMap tile host, the only third-party asset in the app
//    (MAP_TILES=false removes it again and the routes render as a tile-less SVG track).
var mapTiles = ParseBool(Environment.GetEnvironmentVariable("MAP_TILES"), fallback: true);
builder.Services.AddNetSecureHeaders(options =>
{
    options.ApplyPreset(SecurePresets.BlazorWebSocket());
    // Standalone Docker deployments may serve plain HTTP. HSTS is therefore only emitted for
    // HTTPS requests, and upgrade-insecure-requests is added to the CSP by a custom policy only
    // on HTTPS; over plain HTTP both would rewrite the app's own assets and SignalR to https://.
    options.EmitHstsOnlyOverHttps = true;
    options.Csp = options.Csp with
    {
        BaseUri = "'self'",
        RequireTrustedTypesFor = string.Empty,
        TrustedTypes = string.Empty,
        EnableUpgradeInsecureRequests = false,
        ImgSrc = mapTiles
            ? $"{options.Csp.ImgSrc} {TileMap.TileHost}".Trim()
            : options.Csp.ImgSrc,
    };
    options.CustomPolicies.Add(new HttpsUpgradeInsecureRequestsPolicy());

    if (mapTiles)
    {
        // credentialless instead of require-corp: map tiles are cross-origin images and COEP's
        // require-corp blocks them in every browser that does not honour crossorigin on <image>.
        // credentialless keeps COOP isolation and the CORP header while allowing those images
        // (they are fetched without credentials). Browsers without support simply ignore COEP.
        options.CoepValue = "credentialless";
    }
});

// Kestrel should not advertise itself (SafeWebCore strips what it can, this removes the header).
builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);


var app = builder.Build();
var dashboardSettings = app.Services.GetRequiredService<IOptions<DashboardOptions>>().Value;

// Home Assistant ingress serves the app below /api/hassio_ingress/<token>/. Set PathBase before
// routing and static assets so Blazor's <BasePath />, links, cookies and redirects stay inside that
// changing prefix. The middleware also accepts a prefix that is still present on the path.
app.Use(async (context, next) =>
{
    IngressPath.Apply(context.Request);
    await next(context);
});

// Trust X-Forwarded-Proto / X-Forwarded-For from loopback and private networks (Docker bridge
// networks, Home Assistant ingress and typical LAN reverse proxies). Without this, a container
// behind a TLS-terminating proxy sees plain HTTP and would drop HSTS, CSP upgrade-insecure-requests
// and the Secure cookie flag even though the browser is on HTTPS.
app.UseForwardedHeaders(CreateForwardedHeadersOptions());

// Explicit routing keeps the ingress path-base middleware ahead of endpoint selection. Minimal APIs
// add routing implicitly, but the automatic middleware runs before this point.
app.UseRouting();

// Resolve the UI culture before Blazor components and scoped services are created.
app.UseRequestLocalization(app.Services.GetRequiredService<IOptions<RequestLocalizationOptions>>().Value);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

// SafeWebCore: security headers (CSP with nonce, HSTS only over HTTPS, frame-ancestors, ...).
app.UseNetSecureHeaders();

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

// Locked database (no master password yet): send the browser to /unlock, answer the API with 423.
app.Use(async (context, next) =>
{
    var database = context.RequestServices.GetRequiredService<DashboardDatabase>();
    if (!database.IsLocked || AllowsWhenLocked(context.Request.Path))
    {
        await next(context);
        return;
    }

    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.StatusCode = StatusCodes.Status423Locked;
        await context.Response.WriteAsJsonAsync(new
        {
            error = "locked",
            message = "The dashboard database is locked. Enter the master password on /unlock.",
        });
        return;
    }

    context.Response.Redirect(IngressPath.Combine(context.Request, "/unlock"));
});

// First-run onboarding: without Toyota credentials, send the browser to the Toyota login page.
app.Use(async (context, next) =>
{
    if (HttpMethods.IsGet(context.Request.Method)
        && !ToyotaOnboardingGate.AllowsWithoutCredentials(context.Request.Path))
    {
        var credentials = context.RequestServices.GetRequiredService<CredentialStore>();
        if (!await credentials.HasToyotaCredentialsAsync(context.RequestAborted).ConfigureAwait(false))
        {
            context.Response.Redirect(IngressPath.Combine(context.Request, ToyotaOnboardingGate.LoginPath));
            return;
        }
    }

    await next(context);
});

app.MapStaticAssets();
app.MapHealthEndpoints();
app.MapDashboardApi(dashboardSettings.RequiresLogin);
app.MapDashboardAuthEndpoints(app.Services);

// Cookie-backed UI preferences. The forms are same-site POSTs and redirect only to a local path.
app.MapPost("/preferences/theme", (HttpContext context, IFormCollection form) =>
{
    var theme = UiPreferences.NormalizeTheme(form["theme"].ToString());
    context.Response.Cookies.Append(
        UiPreferences.ThemeCookie,
        theme,
        UiPreferences.CreateCookieOptions(context.Request, DateTimeOffset.UtcNow.AddYears(1)));

    return Results.Redirect(IngressPath.Combine(
        context.Request,
        UiPreferences.SafeReturnUrl(form["returnUrl"].ToString())));
}).DisableAntiforgery().AllowAnonymous();

app.MapPost("/preferences/culture", (HttpContext context, IFormCollection form) =>
{
    var culture = DashboardLocalizer.Normalize(form["culture"].ToString());
    var value = CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture));
    context.Response.Cookies.Append(
        UiPreferences.CultureCookie,
        value,
        UiPreferences.CreateCookieOptions(context.Request, DateTimeOffset.UtcNow.AddYears(1)));

    return Results.Redirect(IngressPath.Combine(
        context.Request,
        UiPreferences.SafeReturnUrl(form["returnUrl"].ToString())));
}).DisableAntiforgery().AllowAnonymous();

// Master-password prompt for a database that already exists but has no key available.
app.MapPost("/auth/unlock", async (HttpContext context, DashboardDatabase database, IFormCollection form) =>
{
    var password = form["password"].ToString();
    var rememberValue = form["remember"].ToString();
    var remember = rememberValue.Equals("on", StringComparison.OrdinalIgnoreCase)
                   || rememberValue.Equals("true", StringComparison.OrdinalIgnoreCase);

    if (string.IsNullOrWhiteSpace(password))
    {
        return Results.Redirect(IngressPath.Combine(context.Request, "/unlock?error=1"));
    }

    var unlocked = await database.TryUnlockAsync(password, remember, context.RequestAborted);
    return Results.Redirect(IngressPath.Combine(context.Request, unlocked ? "/" : "/unlock?error=1"));
}).DisableAntiforgery().AllowAnonymous();

var razorComponents = app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
if (dashboardSettings.RequiresLogin)
{
    razorComponents.RequireAuthorization();
}

app.Run();
return 0;

static ForwardedHeadersOptions CreateForwardedHeadersOptions()
{
    var options = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
    };

    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("10.0.0.0/8"));
    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("172.16.0.0/12"));
    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("192.168.0.0/16"));
    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("fc00::/7"));
    return options;
}

static string FirstNonEmpty(params string?[] values)
{
    foreach (var value in values)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            return value;
        }
    }

    return string.Empty;
}

static int ParseInt(string? value, int fallback) =>
    int.TryParse(value, out var parsed) ? parsed : fallback;

static double ParseDouble(string? value, double fallback) =>
    double.TryParse(value, System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;

// A weather coordinate has no sensible "fallback": an empty or malformed value must mean "not set",
// so the probe falls back to the vehicle's own position instead of querying 0,0.
static double? ParseNullableDouble(string? value, double? fallback) =>
    !string.IsNullOrWhiteSpace(value) &&
    double.TryParse(value, System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out var parsed)
        ? parsed
        : fallback;

static bool ParseBool(string? value, bool fallback) =>
    bool.TryParse(value, out var parsed) ? parsed : fallback;

// A dedicated HttpClient per external provider, with a User-Agent where the service terms ask for one.
static HttpClient CreateHttpClient(TimeSpan timeout, string? userAgent = null)
{
    var client = new HttpClient { Timeout = timeout };
    if (!string.IsNullOrWhiteSpace(userAgent))
    {
        client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
    }

    return client;
}

// While locked, only the unlock page, auth endpoints, health and static assets are reachable.
static bool AllowsWhenLocked(PathString path)
{
    var value = path.Value ?? "/";

    if (value is "/unlock" or "/login" or "/healthz")
    {
        return true;
    }

    return value.StartsWith("/auth/", StringComparison.OrdinalIgnoreCase)
        || value.StartsWith("/_framework", StringComparison.OrdinalIgnoreCase)
        || value.StartsWith("/_blazor", StringComparison.OrdinalIgnoreCase)
        || value.StartsWith("/_content", StringComparison.OrdinalIgnoreCase)
        || Path.HasExtension(value);
}

// Container HEALTHCHECK: one HTTP call to /healthz on the same process port.
static async Task<int> HealthCheckAsync()
{
    var port = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")?.Split(';', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
               ?? "8080";

    try
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        using var response = await client.GetAsync($"http://127.0.0.1:{port}/healthz").ConfigureAwait(false);
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UriFormatException)
    {
        return 1;
    }
}
