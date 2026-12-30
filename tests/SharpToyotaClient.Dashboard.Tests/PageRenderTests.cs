using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SharpToyotaClient.Dashboard.Components.Pages;
using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Localization;
using SharpToyotaClient.Dashboard.Services;
using SharpToyotaClient.Dashboard.Services.HomeAssistant;
using SharpToyotaClient.Dashboard.Services.Planning;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>
/// Renders the Blazor pages server-side with seeded data, so Razor runtime errors and missing
/// markup in the trips/statistics views fail the build instead of the container.
/// </summary>
public sealed class PageRenderTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public async Task Statistics_page_renders_the_service_reminder_and_recurring_routes()
    {
        await using var db = new TestDatabase();
        await SeedAsync(db);

        var html = await RenderAsync<Statistics>(db);

        Assert.Contains("Service reminder", html, StringComparison.Ordinal);
        Assert.Contains("Next service at", html, StringComparison.Ordinal);
        Assert.Contains("Recurring routes", html, StringComparison.Ordinal);
        Assert.Contains("Avg consumption", html, StringComparison.Ordinal);
        Assert.Contains("52.09, 5.12", html, StringComparison.Ordinal);
        Assert.Contains("kWh/100 km", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Planner_page_renders_the_form_and_the_range_language()
    {
        await using var db = new TestDatabase();
        await SeedAsync(db);

        var html = await RenderAsync<Planner>(db);

        Assert.Contains("Will it make it?", html, StringComparison.Ordinal);
        Assert.Contains("Use car position", html, StringComparison.Ordinal);
        Assert.Contains("Start SOC", html, StringComparison.Ordinal);
        Assert.Contains("Reserve", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Energy_page_renders_the_budget_and_charging_sessions()
    {
        await using var db = new TestDatabase();
        await SeedAsync(db);

        var html = await RenderAsync<Energy>(db);

        Assert.Contains("Where the energy went", html, StringComparison.Ordinal);
        Assert.Contains("Charging sessions", html, StringComparison.Ordinal);
        Assert.Contains("Standby / vampire drain", html, StringComparison.Ordinal);
        Assert.Contains("Per month", html, StringComparison.Ordinal);
        Assert.Contains("AC vs DC", html, StringComparison.Ordinal);
        Assert.Contains("kWh/100 km", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Settings_page_renders_the_ev_profile_picker_and_presets()
    {
        await using var db = new TestDatabase();
        await SeedAsync(db);
        await db.Settings.SetAsync(
            EvSettingsProvider.ProfileKey("VIN1"),
            "bz4x-2022-launch-edition");

        var html = await RenderAsync<Settings>(db);

        Assert.Contains("EV profile", html, StringComparison.Ordinal);
        Assert.Contains("Automatic", html, StringComparison.Ordinal);
        Assert.Contains("bz4x-2022-launch-edition", html, StringComparison.Ordinal);
        Assert.Contains("Launch Edition", html, StringComparison.Ordinal);
        Assert.Contains("19.4", html, StringComparison.Ordinal);
        Assert.Contains("6.6 kW (1-phase)", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Settings_page_renders_the_ambient_temperature_providers()
    {
        await using var db = new TestDatabase();
        await SeedAsync(db);

        var html = await RenderAsync<Settings>(db);

        Assert.Contains("Outside temperature", html, StringComparison.Ordinal);
        Assert.Contains("weather-provider", html, StringComparison.Ordinal);
        // Every provider is listed, with Open-Meteo documented as the default.
        Assert.Contains("value=\"open-meteo\"", html, StringComparison.Ordinal);
        Assert.Contains("value=\"brightsky\"", html, StringComparison.Ordinal);
        Assert.Contains("value=\"met-no\"", html, StringComparison.Ordinal);
        Assert.Contains("value=\"openweathermap\"", html, StringComparison.Ordinal);
        Assert.Contains("Open-Meteo", html, StringComparison.Ordinal);
        Assert.Contains("(default)", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Toyota_login_page_renders_the_account_form()
    {
        await using var db = new TestDatabase();

        var html = await RenderAsync<ToyotaLogin>(db);

        Assert.Contains("Sign in with your Toyota account", html, StringComparison.Ordinal);
        Assert.Contains("for=\"toyota-login-email\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"toyota-login-email\"", html, StringComparison.Ordinal);
        Assert.Contains("autocomplete=\"username\"", html, StringComparison.Ordinal);
        Assert.Contains("for=\"toyota-login-password\"", html, StringComparison.Ordinal);
        Assert.Contains("autocomplete=\"current-password\"", html, StringComparison.Ordinal);
        Assert.Contains("type=\"password\"", html, StringComparison.Ordinal);
        Assert.Contains("required", html, StringComparison.Ordinal);
        Assert.Contains("Sign in and sync", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Trips_page_renders_the_route_controls()
    {
        await using var db = new TestDatabase();
        await SeedAsync(db);

        var html = await RenderAsync<Trips>(db);

        Assert.Contains("Download CSV", html, StringComparison.Ordinal);
        Assert.Contains("km/h", html, StringComparison.Ordinal);
        Assert.Contains("href=\"trips?trip=", html, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"/trips?trip=", html, StringComparison.Ordinal);
        Assert.DoesNotContain("No trips in this period", html, StringComparison.Ordinal);
    }

    private static async Task SeedAsync(TestDatabase db)
    {
        await db.Vehicles.UpsertAsync(new VehicleRecord(
            "VIN1", "Test car", "Yaris", 2024, true, true, true, Now.AddDays(-30), Now));

        await db.Snapshots.AddAsync(TestDatabase.Snapshot(
            captured: Now.AddDays(-10), battery: 70, evRange: null) with { OdometerKm = 10_000 });
        await db.Snapshots.AddAsync(TestDatabase.Snapshot(
            captured: Now.AddDays(-5), battery: 80, evRange: null) with { OdometerKm = 12_000 });
        await db.Snapshots.AddAsync(TestDatabase.Snapshot(
            captured: Now.AddHours(-1), battery: 78, evRange: null) with { OdometerKm = 14_900 });

        await db.Snapshots.AddAsync(TestDatabase.Snapshot(
            captured: Now.AddDays(-2).AddHours(1), battery: 32, evRange: 130) with
        {
            ChargingStatus = "CHARGING",
            OdometerKm = 14_700,
        });
        await db.Snapshots.AddAsync(TestDatabase.Snapshot(
            captured: Now.AddDays(-2).AddHours(3), battery: 58, evRange: 250) with
        {
            ChargingStatus = "CHARGING",
            OdometerKm = 14_700,
        });
        await db.Snapshots.AddAsync(TestDatabase.Snapshot(
            captured: Now.AddDays(-2).AddHours(4), battery: 62, evRange: 270) with
        {
            ChargingStatus = "NOT_CHARGING",
            OdometerKm = 14_700,
        });

        var route = TripRepository.SerialiseRoute([(52.09, 5.12), (52.15, 5.05), (52.22, 4.95)]);
        await db.Trips.UpsertManyAsync("VIN1",
        [
            new TripRecord
            {
                TripId = "trip-1",
                Vin = "VIN1",
                StartedUtc = Now.AddDays(-3),
                EndedUtc = Now.AddDays(-3).AddMinutes(38),
                DistanceKm = 23,
                DurationMinutes = 38,
                AvgSpeedKmh = 36.3,
                MaxSpeedKmh = 82,
                StartLat = 52.09,
                StartLon = 5.12,
                EndLat = 52.22,
                EndLon = 4.95,
                RouteJson = route,
                SyncedUtc = Now,
            },
            new TripRecord
            {
                TripId = "trip-2",
                Vin = "VIN1",
                StartedUtc = Now.AddDays(-1),
                EndedUtc = Now.AddDays(-1).AddMinutes(40),
                DistanceKm = 24,
                DurationMinutes = 40,
                AvgSpeedKmh = 36,
                MaxSpeedKmh = 84,
                StartLat = 52.0903,
                StartLon = 5.1202,
                EndLat = 52.2202,
                EndLon = 4.9503,
                RouteJson = route,
                SyncedUtc = Now,
            },
        ]);

        await db.Energy.UpsertTripEnergyAsync(
        [
            new TripEnergyRecord("trip-1", "VIN1", Now.AddDays(-3), 23, 4.2, 18.3, 80, 73, "soc", Now),
            new TripEnergyRecord("trip-2", "VIN1", Now.AddDays(-1), 24, 4.4, 18.3, 73, 66, "soc", Now),
        ]);
    }

    private static async Task<string> RenderAsync<TComponent>(TestDatabase db)
        where TComponent : IComponent
    {
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddSingleton(db.Database);
        services.AddSingleton(db.Vehicles);
        services.AddSingleton(db.Snapshots);
        services.AddSingleton(db.Trips);
        services.AddSingleton(db.SyncRuns);
        services.AddSingleton(db.Settings);
        services.AddSingleton(db.SecretStore);
        services.AddSingleton(db.Energy);
        services.AddSingleton(db.EvSettings);
        services.AddSingleton(db.WeatherSettings);
        services.AddSingleton(db.Analytics);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment());
        services.Configure<DashboardOptions>(options =>
        {
            options.ServiceIntervalKm = 15_000;
            options.MaxTripsPerQuery = 500;
        });
        services.Configure<ToyotaClientOptions>(_ => { });
        services.Configure<ToyotaApiSettings>(_ => { });
        services.Configure<MqttOptions>(_ => { });
        services.AddSingleton<MqttSettingsProvider>();
        services.AddSingleton<MqttConnection>();
        services.AddSingleton<CredentialStore>();
        services.AddSingleton<ToyotaSession>();
        services.AddSingleton<SyncCoordinator>();
        services.AddSingleton<NavigationManager>(new TestNavigationManager());
        services.AddSingleton(new DashboardLocalizer("en"));

        // Route planner dependencies for the planner page test.
        var planningOptions = Microsoft.Extensions.Options.Options.Create(new PlanningOptions());
        services.AddSingleton(planningOptions);
        services.AddSingleton<IRouteProvider>(new BRouterRouteProvider(new HttpClient(), planningOptions));
        services.AddSingleton<RoutingProviderRegistry>();
        services.AddSingleton<IRouteWeatherSource>(new OpenMeteoRouteWeather(new HttpClient(), planningOptions));
        services.AddSingleton<IChargePointSource>(new CompositeChargePointSource([]));
        services.AddSingleton<RoutePlannerService>();

        // Route calibration (phase 4) for the settings page test.
        var tripWeather = new TripWeatherRepository(db.Database);
        services.AddSingleton(tripWeather);
        services.AddSingleton(new HistoricalWeatherBackfill(
            new HttpClient(),
            db.Trips,
            tripWeather,
            planningOptions,
            NullLogger<HistoricalWeatherBackfill>.Instance));
        services.AddSingleton<RouteCalibrationService>();

        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<TComponent>(ParameterView.Empty);
            return output.ToHtmlString();
        });
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager()
        {
            Initialize("http://localhost/", "http://localhost/");
        }

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;

        public string ApplicationName { get; set; } = "SharpToyotaClient.Dashboard.Tests";

        public string ContentRootPath { get; set; } = Path.GetTempPath();

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
