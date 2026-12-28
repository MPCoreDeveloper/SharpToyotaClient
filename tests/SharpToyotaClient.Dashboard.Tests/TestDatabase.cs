using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SharpCoreDB;
using SharpCoreDB.VectorSearch;
using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>
/// Creates a real (temporary, encrypted) SharpCoreDB database per test class so the repositories are
/// exercised against the engine the container uses, without touching the network or a shared file.
/// </summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private readonly ServiceProvider _provider;
    private readonly string _directory;

    /// <summary>Service provider of the test container (lets a test resolve the vector optimizer).</summary>
    public IServiceProvider Services => _provider;

    /// <summary>Which vector optimizer the container resolved, or <c>not registered</c>.</summary>
    public string VectorOptimizer { get; }

    public TestDatabase()
    {
        _directory = Path.Combine(Path.GetTempPath(), "toyota-dash-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);

        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddSharpCoreDB();
        services.AddVectorSupport();
        services.AddOptions<DashboardOptions>().Configure(options =>
        {
            options.DataDirectory = _directory;
            options.DatabasePassword = "unit-test-password";
        });

        _provider = services.BuildServiceProvider();

        Database = new DashboardDatabase(
            _provider.GetRequiredService<DatabaseFactory>(),
            _provider.GetRequiredService<IOptions<DashboardOptions>>(),
            _provider.GetRequiredService<ILogger<DashboardDatabase>>());

        // Vector search is opt-in through DI: resolve the optimizer once so the engine can hand it to
        // the planner (the core's setter is internal, so registration happens in the factory).
        VectorOptimizer =
            _provider.GetService<SharpCoreDB.VectorSearch.VectorQueryOptimizer>()?.GetType().Name
            ?? _provider.GetService<SharpCoreDB.Interfaces.IVectorQueryOptimizer>()?.GetType().Name
            ?? "not registered";

        Vehicles = new VehicleRepository(Database);
        Snapshots = new SnapshotRepository(Database);
        Trips = new TripRepository(Database);
        SyncRuns = new SyncRunRepository(Database);
        Settings = new SettingsRepository(Database);
        Secrets = new SecretRepository(Database);
        SecretStore = new SecretStore(Database, Secrets);
        Energy = new EnergyRepository(Database);
        WeatherSettings = new WeatherSettingsProvider(
            Settings,
            SecretStore,
            _provider.GetRequiredService<IOptions<DashboardOptions>>());
        EvSettings = new EvSettingsProvider(
            Settings,
            Vehicles,
            _provider.GetRequiredService<IOptions<DashboardOptions>>());
        Analytics = new EvAnalyticsService(
            Snapshots,
            Trips,
            Energy,
            EvSettings,
            _provider.GetRequiredService<IOptions<DashboardOptions>>(),
            NullLogger<EvAnalyticsService>.Instance);
    }

    /// <summary>The database under test.</summary>
    public DashboardDatabase Database { get; }

    /// <summary>Vehicle repository bound to <see cref="Database"/>.</summary>
    public VehicleRepository Vehicles { get; }

    /// <summary>Snapshot repository bound to <see cref="Database"/>.</summary>
    public SnapshotRepository Snapshots { get; }

    /// <summary>Trip repository bound to <see cref="Database"/>.</summary>
    public TripRepository Trips { get; }

    /// <summary>Sync-run repository bound to <see cref="Database"/>.</summary>
    public SyncRunRepository SyncRuns { get; }

    /// <summary>Settings repository bound to <see cref="Database"/>.</summary>
    public SettingsRepository Settings { get; }

    /// <summary>Secret repository bound to <see cref="Database"/>.</summary>
    public SecretRepository Secrets { get; }

    /// <summary>Secret store (encryption + repository) bound to <see cref="Database"/>.</summary>
    public SecretStore SecretStore { get; }

    /// <summary>EV energy repository bound to <see cref="Database"/>.</summary>
    public EnergyRepository Energy { get; }

    /// <summary>EV parameter resolver bound to <see cref="Database"/>.</summary>
    public EvSettingsProvider EvSettings { get; }

    /// <summary>Ambient-temperature settings resolver bound to <see cref="Database"/>.</summary>
    public WeatherSettingsProvider WeatherSettings { get; }

    /// <summary>Energy analytics orchestrator bound to <see cref="Database"/>.</summary>
    public EvAnalyticsService Analytics { get; }

    /// <summary>Creates a credential store on top of this database.</summary>
    public CredentialStore CreateCredentialStore(string environmentName = "Development") =>
        new(
            SecretStore,
            Settings,
            Database,
            Microsoft.Extensions.Options.Options.Create(new ToyotaClientOptions()),
            new FakeHostEnvironment(environmentName),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<CredentialStore>.Instance);

    /// <summary>Builds a sample snapshot for a VIN.</summary>
    public static SnapshotRecord Snapshot(
        string vin = "VIN1",
        DateTimeOffset? captured = null,
        int? battery = 78,
        double? evRange = 41.2,
        double? latitude = 52.0907,
        double? longitude = 5.1214)
    {
        var moment = captured ?? DateTimeOffset.UtcNow;
        return new SnapshotRecord
        {
            Id = SnapshotId.New(moment),
            Vin = vin,
            CapturedUtc = moment,
            StoredUtc = moment,
            Source = "sync",
            BatteryLevel = battery,
            EvRangeKm = evRange,
            Latitude = latitude,
            Longitude = longitude,
        };
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Database.DisposeAsync();
        await _provider.DisposeAsync();

        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort cleanup; the temp folder is disposable anyway.
        }
    }
}
