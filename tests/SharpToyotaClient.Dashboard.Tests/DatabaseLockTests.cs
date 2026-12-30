using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SharpCoreDB;
using SharpCoreDB.VectorSearch;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Locked-mode behaviour: existing database without a master password.</summary>
public sealed class DatabaseLockTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "toyota-tests", Guid.NewGuid().ToString("N"));
    private readonly ServiceProvider _provider;
    private readonly DatabaseFactory _factory;
    private readonly ILogger<DashboardDatabase> _logger;

    public DatabaseLockTests()
    {
        Directory.CreateDirectory(_directory);

        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));
        services.AddSharpCoreDB();
        services.AddVectorSupport();

        _provider = services.BuildServiceProvider();
        _factory = _provider.GetRequiredService<DatabaseFactory>();
        _logger = _provider.GetRequiredService<ILogger<DashboardDatabase>>();
    }

    public void Dispose()
    {
        _provider.Dispose();

        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort.
        }
    }

    [Fact]
    public async Task Wrong_password_keeps_the_database_locked_and_never_truncates_it()
    {
        var created = Create("right-password");
        Assert.False(created.IsLocked);
        await created.DisposeAsync();

        var databaseFile = Path.Combine(_directory, "toyotaclient.scdb");
        var lengthAfterCreate = new FileInfo(databaseFile).Length;
        Assert.True(lengthAfterCreate > 0);

        var locked = Create(string.Empty);
        try
        {
            Assert.True(locked.IsLocked);
            Assert.Equal(MasterKeyOrigin.Missing, locked.KeyOrigin);

            Assert.False(await locked.TryUnlockAsync("wrong-password", remember: false));
            Assert.True(locked.IsLocked);
            Assert.Equal(lengthAfterCreate, new FileInfo(databaseFile).Length);

            Assert.True(await locked.TryUnlockAsync("right-password", remember: false));
            Assert.False(locked.IsLocked);
            Assert.Equal(MasterKeyOrigin.Missing, locked.KeyOrigin);
        }
        finally
        {
            await locked.DisposeAsync();
        }
    }

    [Fact]
    public async Task Remembering_the_master_password_writes_the_key_file()
    {
        var created = Create("right-password");
        await created.DisposeAsync();

        var locked = Create(string.Empty);
        try
        {
            Assert.True(await locked.TryUnlockAsync("right-password", remember: true));
            Assert.Equal(MasterKeyOrigin.KeyFile, locked.KeyOrigin);
            Assert.Equal("right-password", File.ReadAllText(locked.KeyFilePath));
        }
        finally
        {
            await locked.DisposeAsync();
        }
    }

    private DashboardDatabase Create(string password)
    {
        var options = Options.Create(new DashboardOptions
        {
            DataDirectory = _directory,
            DatabasePassword = password,
            AllowGeneratedMasterKey = false,
        });

        return new DashboardDatabase(
            _factory,
            options,
            _logger,
            _provider.GetRequiredService<SharpCoreDB.Interfaces.IVectorQueryOptimizer>());
    }
}
