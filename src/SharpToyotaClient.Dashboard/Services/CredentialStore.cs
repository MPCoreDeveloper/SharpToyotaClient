using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>
/// Resolves the Toyota account credentials and stores the ones entered in the dashboard.
/// </summary>
/// <remarks>
/// <para>
/// Precedence: dashboard (encrypted database) → <c>TOYOTA_USERNAME</c>/<c>TOYOTA_PASSWORD</c> →
/// configuration / add-on option → <c>TOYOTA_CREDENTIALS_DIR</c> (development only, non-Production) →
/// nothing.
/// </para>
/// <para>
/// Credentials are cached in memory and the cache is invalidated on save/clear, so the sync worker picks
/// up a change on its next call without restarting the process. Passwords never leave this class except
/// towards <c>MyToyotaClient</c>.
/// </para>
/// </remarks>
public sealed class CredentialStore(
    SecretStore secrets,
    SettingsRepository settings,
    DashboardDatabase database,
    IOptions<ToyotaClientOptions> configured,
    IHostEnvironment environment,
    ILogger<CredentialStore> logger)
{
    /// <summary>Setting key for the Toyota account name (not a secret).</summary>
    public const string UsernameKey = "toyota.username";

    /// <summary>Secret key for the Toyota account password.</summary>
    public const string PasswordSecretKey = "toyota.password";

    private readonly Lock _sync = new();
    private ToyotaCredentials? _cached;
    private bool _loaded;

    /// <summary>Raised when the credentials were saved or cleared.</summary>
    public event Action? Changed;

    /// <summary>Returns the effective credentials, or <see langword="null"/> when none are configured.</summary>
    public async Task<ToyotaCredentials?> GetToyotaCredentialsAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (_loaded)
            {
                return _cached;
            }
        }

        var resolved = await ResolveAsync(cancellationToken).ConfigureAwait(false);

        lock (_sync)
        {
            _cached = resolved;
            _loaded = true;
        }

        return resolved;
    }

    /// <summary>True when some credential source is configured.</summary>
    public async Task<bool> HasToyotaCredentialsAsync(CancellationToken cancellationToken = default) =>
        await GetToyotaCredentialsAsync(cancellationToken).ConfigureAwait(false) is not null;

    /// <summary>Stores the Toyota credentials in the encrypted database.</summary>
    public async Task SaveToyotaCredentialsAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        if (database.IsLocked)
        {
            throw new DatabaseLockedException();
        }

        await settings.SetAsync(UsernameKey, username.Trim(), cancellationToken).ConfigureAwait(false);
        await secrets.SetAsync(PasswordSecretKey, password, cancellationToken).ConfigureAwait(false);

        logger.LogInformation("Toyota credentials saved in the dashboard for {Account}", Mask(username));
        Invalidate();
    }

    /// <summary>Removes the dashboard-stored credentials (environment values still apply).</summary>
    public async Task ClearToyotaCredentialsAsync(CancellationToken cancellationToken = default)
    {
        if (database.IsLocked)
        {
            throw new DatabaseLockedException();
        }

        await settings.RemoveAsync(UsernameKey, cancellationToken).ConfigureAwait(false);
        await secrets.RemoveAsync(PasswordSecretKey, cancellationToken).ConfigureAwait(false);

        logger.LogInformation("Dashboard-stored Toyota credentials removed");
        Invalidate();
    }

    private async Task<ToyotaCredentials?> ResolveAsync(CancellationToken cancellationToken)
    {
        if (!database.IsLocked)
        {
            try
            {
                var username = await settings.GetAsync(UsernameKey, cancellationToken).ConfigureAwait(false);
                var password = await secrets.GetAsync(PasswordSecretKey, cancellationToken).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(username) && !string.IsNullOrWhiteSpace(password))
                {
                    return new ToyotaCredentials(username, password, CredentialSource.Dashboard);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not read dashboard-stored credentials");
            }
        }

        var environmentUser = Environment.GetEnvironmentVariable("TOYOTA_USERNAME");
        var environmentPassword = Environment.GetEnvironmentVariable("TOYOTA_PASSWORD");
        if (!string.IsNullOrWhiteSpace(environmentUser) && !string.IsNullOrWhiteSpace(environmentPassword))
        {
            return new ToyotaCredentials(environmentUser, environmentPassword, CredentialSource.Environment);
        }

        var configuredOptions = configured.Value;
        if (!string.IsNullOrWhiteSpace(configuredOptions.Username) && !string.IsNullOrWhiteSpace(configuredOptions.Password))
        {
            return new ToyotaCredentials(configuredOptions.Username, configuredOptions.Password, CredentialSource.Configuration);
        }

        return ReadDevelopmentFolder();
    }

    private ToyotaCredentials? ReadDevelopmentFolder()
    {
        var folder = Environment.GetEnvironmentVariable("TOYOTA_CREDENTIALS_DIR");
        if (string.IsNullOrWhiteSpace(folder) || environment.IsProduction())
        {
            return null;
        }

        try
        {
            var usernamePath = Path.Combine(folder, "ToyotaClientUsername.txt");
            var passwordPath = Path.Combine(folder, "ToyotaClientPassword.txt");

            if (!File.Exists(usernamePath) || !File.Exists(passwordPath))
            {
                return null;
            }

            var username = File.ReadAllText(usernamePath).Trim();
            var password = File.ReadAllText(passwordPath).Trim();

            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            {
                return null;
            }

            logger.LogInformation(
                "Development credentials loaded from {Folder} for {Account} (TOYOTA_CREDENTIALS_DIR)",
                folder, Mask(username));

            return new ToyotaCredentials(username, password, CredentialSource.DevelopmentFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not read development credentials from {Folder}", folder);
            return null;
        }
    }

    private void Invalidate()
    {
        lock (_sync)
        {
            _cached = null;
            _loaded = false;
        }

        Changed?.Invoke();
    }

    private static string Mask(string account)
    {
        var at = account.IndexOf('@', StringComparison.Ordinal);
        return at <= 1 ? "***" : $"***{account[at..]}";
    }
}
