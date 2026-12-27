using Microsoft.Extensions.Options;
using SharpToyotaClient.Interfaces;
using SharpToyotaClient.Services;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>
/// Long-lived wrapper around <see cref="IMyToyotaClient"/> that owns the sign-in state and rebuilds the
/// client whenever the credentials change (for example after saving them in Settings).
/// </summary>
/// <remarks>
/// <para>
/// The Toyota client caches its bearer token but a long-running container outlives that token, so every
/// operation runs through <see cref="ExecuteAsync{T}"/>, which signs in on demand, retries once after a
/// fresh sign-in when the token expired, and serialises calls so two sync cycles never authenticate at
/// the same time.
/// </para>
/// <para>
/// Credentials never appear in logs; only the account domain is logged, plus the source of the
/// credentials (dashboard / environment / configuration / development folder).
/// </para>
/// </remarks>
public sealed class ToyotaSession : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CredentialStore _credentials;
    private readonly IOptions<ToyotaApiSettings> _apiSettings;
    private readonly string _tokenCachePath;
    private readonly ILogger<ToyotaSession> _logger;
    private IMyToyotaClient? _client;
    private string? _fingerprint;
    private bool _signedIn;

    /// <summary>Creates the session; the actual client is built on first use.</summary>
    public ToyotaSession(
        CredentialStore credentials,
        IOptions<ToyotaApiSettings> apiSettings,
        IOptions<DashboardOptions> dashboardOptions,
        ILogger<ToyotaSession> logger)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(apiSettings);

        _credentials = credentials;
        _apiSettings = apiSettings;
        _logger = logger;
        _tokenCachePath = Path.Combine(dashboardOptions.Value.DataDirectory, "toyota-tokens.json");
    }

    /// <summary>True when a credential source is configured.</summary>
    public Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default) =>
        _credentials.HasToyotaCredentialsAsync(cancellationToken);

    /// <summary>Runs an API call, signing in first and retrying once after a token failure.</summary>
    public async Task<TResult> ExecuteAsync<TResult>(
        Func<IMyToyotaClient, CancellationToken, Task<TResult>> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var client = await EnsureClientAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                return await action(client, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsAuthFailure(ex))
            {
                _logger.LogInformation("Toyota session expired ({Type}); signing in again", ex.GetType().Name);
                _signedIn = false;
                await SignInAsync(client, cancellationToken).ConfigureAwait(false);
                return await action(client, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Signs in eagerly (used by the sync worker before the first cycle).</summary>
    public async Task<bool> SignInAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureClientAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _gate.Dispose();
        (_client as IDisposable)?.Dispose();
    }

    private async Task<IMyToyotaClient> EnsureClientAsync(CancellationToken cancellationToken)
    {
        var credentials = await _credentials.GetToyotaCredentialsAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException(
                "Toyota credentials are not configured. Open Settings → Toyota account and save your MyToyota e-mail and password " +
                "(or set TOYOTA_USERNAME/TOYOTA_PASSWORD).");

        if (_client is null || !string.Equals(_fingerprint, credentials.Fingerprint, StringComparison.Ordinal))
        {
            (_client as IDisposable)?.Dispose();
            _client = BuildClient(credentials);
            _fingerprint = credentials.Fingerprint;
            _signedIn = false;

            _logger.LogInformation(
                "Toyota client configured for {Account} (source: {Source})",
                MaskAccount(credentials.Username),
                credentials.Source);
        }

        await SignInAsync(_client, cancellationToken).ConfigureAwait(false);
        return _client;
    }

    private IMyToyotaClient BuildClient(ToyotaCredentials credentials) =>
        new MyToyotaClient(_apiSettings.Value)
            .UseCredentials(credentials.Username, credentials.Password)
            .UseTimeout(60)
            .UseBypassSslValidation(false)
            .UseTokenCaching(true)
            .UseTokenCacheFilename(_tokenCachePath)
            .UseLogger(message => _logger.LogDebug("Toyota client: {Message}", message));

    private async Task SignInAsync(IMyToyotaClient client, CancellationToken cancellationToken)
    {
        if (_signedIn)
        {
            return;
        }

        var success = await client.LoginAsync(cancellationToken).ConfigureAwait(false);
        if (!success)
        {
            throw new InvalidOperationException(
                "Toyota sign-in failed. Verify the MyToyota e-mail/password in Settings (or TOYOTA_USERNAME/TOYOTA_PASSWORD) " +
                "and that the account is not blocked.");
        }

        _signedIn = true;
        _logger.LogInformation("Toyota sign-in succeeded");
    }

    private static bool IsAuthFailure(Exception exception) =>
        exception switch
        {
            UnauthorizedAccessException => true,
            HttpRequestException http => http.StatusCode is System.Net.HttpStatusCode.Unauthorized,
            InvalidOperationException invalid => invalid.Message.Contains("Authentication", StringComparison.OrdinalIgnoreCase)
                || invalid.Message.Contains("access token", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };

    private static string MaskAccount(string account)
    {
        var at = account.IndexOf('@', StringComparison.Ordinal);
        return at <= 1 ? "***" : $"***{account[at..]}";
    }
}
