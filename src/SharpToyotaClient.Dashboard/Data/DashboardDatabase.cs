using Microsoft.Extensions.Options;
using SharpCoreDB;
using SharpCoreDB.Interfaces;

namespace SharpToyotaClient.Dashboard.Data;

/// <summary>Thrown when the database has not been unlocked yet.</summary>
public sealed class DatabaseLockedException() : InvalidOperationException(
    "The dashboard database is locked. Enter the master password on /unlock to continue.");

/// <summary>
/// Owns the single encrypted SharpCoreDB instance and the master-password lifecycle.
/// </summary>
/// <remarks>
/// <para>
/// The master password comes from <c>SHARPCOREDB_PASSWORD</c>, the add-on option, the generated
/// <c>master.key</c> file, or — when a database already exists and none of those are available — the
/// database stays <b>locked</b> until the user enters the password on the unlock page.
/// </para>
/// <para>
/// All access is funnelled through one <see cref="SemaphoreSlim"/>; secret values are additionally
/// protected with <see cref="SecretProtector"/> using a key derived from the master password, so a
/// copied row is useless without it.
/// </para>
/// </remarks>
public sealed class DashboardDatabase : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly DatabaseFactory _factory;
    private readonly ILogger<DashboardDatabase> _logger;
    private IDatabase? _database;
    private string? _masterPassword;
    private byte[]? _secretKey;

    /// <summary>Resolves the master password and opens the database, or starts in locked mode.</summary>
    public DashboardDatabase(
        DatabaseFactory factory,
        IOptions<DashboardOptions> options,
        ILogger<DashboardDatabase> logger)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(options);

        _factory = factory;
        _logger = logger;
        var settings = options.Value;

        Directory.CreateDirectory(settings.DataDirectory);
        DatabasePath = settings.DatabasePath;
        KeyFilePath = settings.MasterKeyPath;

        var configuredFromEnvironment =
            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SHARPCOREDB_PASSWORD"));

        var resolution = MasterKeyResolver.Resolve(
            KeyFilePath,
            settings.DatabasePassword,
            configuredFromEnvironment,
            File.Exists(DatabasePath),
            settings.AllowGeneratedMasterKey);

        KeyOrigin = resolution.Origin;

        if (!resolution.IsResolved)
        {
            IsLocked = true;
            _logger.LogWarning(
                "Database locked: no master password available. Set SHARPCOREDB_PASSWORD, provide {KeyFile}, or unlock in the UI.",
                KeyFilePath);
            return;
        }

        if (resolution.Origin == MasterKeyOrigin.GeneratedKeyFile)
        {
            _logger.LogWarning(
                "Generated a random database master password in {KeyFile} (owner-only permissions). " +
                "Set SHARPCOREDB_PASSWORD for stronger protection and delete the key file.",
                KeyFilePath);
        }
        else
        {
            _logger.LogInformation("Database master password provided by {Origin}", resolution.Describe());
        }

        if (!TryOpen(resolution.Password!))
        {
            throw new InvalidOperationException(
                $"Could not open the encrypted database at {DatabasePath} with the password from {resolution.Describe()}. " +
                "Verify SHARPCOREDB_PASSWORD / the add-on option / the key file (they must match the password used to create the file).");
        }
    }

    /// <summary>Path of the encrypted database file.</summary>
    public string DatabasePath { get; }

    /// <summary>Path of the master-key file (may not exist).</summary>
    public string KeyFilePath { get; }

    /// <summary>Where the master password came from.</summary>
    public MasterKeyOrigin KeyOrigin { get; private set; }

    /// <summary>True when no master password is available and the store cannot be used yet.</summary>
    public bool IsLocked { get; private set; }

    /// <summary>True when the database answered the last health probe.</summary>
    public bool IsHealthy { get; private set; } = true;

    /// <summary>Attempts to open a locked database with a master password.</summary>
    /// <param name="password">The password entered by the user.</param>
    /// <param name="remember">Persist the password to the key file (0600) when it works.</param>
    public async Task<bool> TryUnlockAsync(
        string password,
        bool remember,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsLocked)
            {
                return true;
            }

            if (!TryOpen(password))
            {
                _logger.LogWarning("Unlock attempt rejected: the master password did not open the database");
                return false;
            }

            if (remember)
            {
                if (MasterKeyResolver.WriteKeyFile(KeyFilePath, password))
                {
                    KeyOrigin = MasterKeyOrigin.KeyFile;
                    _logger.LogInformation("Master password remembered in {KeyFile}", KeyFilePath);
                }
                else
                {
                    _logger.LogWarning("Could not persist the master password to {KeyFile}", KeyFilePath);
                }
            }

            _logger.LogInformation("Database unlocked");
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Protects a secret value with the key derived from the master password.</summary>
    public async Task<string> ProtectSecretAsync(string plaintext, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        var key = await GetSecretKeyAsync(cancellationToken).ConfigureAwait(false);
        return SecretProtector.Protect(plaintext, key);
    }

    /// <summary>Reverses <see cref="ProtectSecretAsync"/>; returns <see langword="null"/> on failure.</summary>
    public async Task<string?> UnprotectSecretAsync(string? payload, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return null;
        }

        try
        {
            var key = await GetSecretKeyAsync(cancellationToken).ConfigureAwait(false);
            return SecretProtector.Unprotect(payload, key);
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException)
        {
            _logger.LogWarning(ex, "Could not decrypt a stored secret; it will be treated as absent");
            return null;
        }
    }

    /// <summary>Executes a read against the database under the process-wide gate.</summary>
    public async ValueTask<TResult> ReadAsync<TResult>(
        Func<IDatabase, TResult> work,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        var database = RequireDatabase();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return work(database);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Executes a write against the database under the process-wide gate.</summary>
    public async ValueTask WriteAsync(
        Action<IDatabase> work,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        var database = RequireDatabase();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            work(database);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Executes work that both reads and writes (upserts) and returns a value.</summary>
    public async ValueTask<TResult> WriteAsync<TResult>(
        Func<IDatabase, TResult> work,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        var database = RequireDatabase();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return work(database);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Executes many statements as one batched write under the process-wide gate.
    /// </summary>
    /// <remarks>
    /// <c>ExecuteBatchSQL</c> flushes once per table instead of once per statement, which is the difference
    /// between a linear and a quadratic write path on a <c>.scdb</c> file: measured on SharpCoreDB 2.3.21,
    /// 2 000 single-row inserts took 6 186 ms against 49 ms for the same rows in one batch. Statements carry
    /// their values inline, so callers render them with <see cref="SqlLiteral"/>.
    /// </remarks>
    /// <param name="statements">Complete SQL statements, executed in order.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async ValueTask WriteBatchAsync(
        IReadOnlyList<string> statements,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(statements);

        if (statements.Count == 0)
        {
            return;
        }

        var database = RequireDatabase();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            database.ExecuteBatchSQL(statements);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Cheap liveness probe used by <c>/healthz</c>; false while locked.</summary>
    public async Task<bool> ProbeAsync(CancellationToken cancellationToken = default)
    {
        if (IsLocked)
        {
            return false;
        }

        try
        {
            await ReadAsync(db => db.ExecuteQuery("SELECT COUNT(*) AS total FROM vehicles"), cancellationToken)
                .ConfigureAwait(false);
            IsHealthy = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            IsHealthy = false;
            _logger.LogWarning(ex, "SharpCoreDB health probe failed");
        }

        return IsHealthy;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync().ConfigureAwait(false);
            _database = null;
        }

        _gate.Dispose();
    }

    private IDatabase RequireDatabase() => _database ?? throw new DatabaseLockedException();

    private bool TryOpen(string password)
    {
        IDatabase? database = null;
        try
        {
            database = _factory.Create(DatabasePath, password);
            DashboardSchema.Apply(database);
            database.ExecuteQuery("SELECT COUNT(*) AS total FROM vehicles");
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Opening the database with the supplied master password failed");

            if (database is not null)
            {
                try
                {
                    database.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
                catch (Exception disposeError)
                {
                    _logger.LogDebug(disposeError, "Disposing the failed database instance failed");
                }
            }

            return false;
        }

        _database = database;
        _masterPassword = password;
        _secretKey = null;
        IsLocked = false;
        IsHealthy = true;
        return true;
    }

    private async Task<byte[]> GetSecretKeyAsync(CancellationToken cancellationToken)
    {
        if (_secretKey is not null)
        {
            return _secretKey;
        }

        var key = await WriteAsync(database =>
        {
            if (_secretKey is not null)
            {
                return _secretKey;
            }

            var rows = database.ExecuteQuery(
                "SELECT value FROM app_settings WHERE key = @key",
                new Dictionary<string, object?> { ["@key"] = SecretProtector.SaltSettingKey });

            var saltText = rows.Count == 0 ? null : rows[0].AsString("value");
            byte[] salt;

            if (string.IsNullOrWhiteSpace(saltText))
            {
                salt = SecretProtector.CreateSalt();
                database.ExecuteSQL(
                    "INSERT INTO app_settings (key, value, updated_utc) VALUES (@key, @value, @updated)",
                    new Dictionary<string, object?>
                    {
                        ["@key"] = SecretProtector.SaltSettingKey,
                        ["@value"] = Convert.ToBase64String(salt),
                        ["@updated"] = DateTimeOffset.UtcNow.ToDb(),
                    });
            }
            else
            {
                salt = Convert.FromBase64String(saltText);
            }

            _secretKey = SecretProtector.DeriveKey(_masterPassword!, salt);
            return _secretKey;
        }, cancellationToken).ConfigureAwait(false);

        return key;
    }
}
