using System.Net; // For CookieContainer
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using SharpToyotaClient.Const;
using SharpToyotaClient.Interfaces;
using SharpToyotaClient.Models;

namespace SharpToyotaClient.Services;

public class MyToyotaClient : IMyToyotaClient
{
    // Private fields
    private readonly HttpClient _httpClient;
    private readonly HttpClientHandler _handler;
    private readonly ToyotaApiSettings _settings;
    private readonly CookieContainer _cookieContainer = new(); // New: CookieContainer
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        // CRITICAL FIX: Do NOT ignore null values. The server expects them.
        // This makes System.Text.Json behave like Newtonsoft.Json in the working example.
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    // Request bodies omit null members: the migrated write endpoints (climate-control v2,
    // electric command) reject unknown/null fields.
    private readonly JsonSerializerOptions _requestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
    private string? _username;
    private string? _password;
    private Action<string>? _logger;
    private int _timeoutInSeconds = 60;
    private TokenCacheItem? _tokenCache;
    private bool _useTokenCaching = true;
    private bool _bypassSslValidation;
    private string _tokenCacheFilename = "toyota_credentials_cache_contains_secrets.json";
    private readonly string _apiKey;
    private const string JsonMediaType = "application/json";

    // Constructors
    public MyToyotaClient()
        : this(new ToyotaApiSettings())
    {
    }

    public MyToyotaClient(ToyotaApiSettings settings)
        : this(settings, customHandler: null)
    {
    }

    public MyToyotaClient(HttpClientHandler? customHandler)
        : this(new ToyotaApiSettings(), customHandler)
    {
    }

    public MyToyotaClient(ToyotaApiSettings settings, HttpClientHandler? customHandler)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

        // The API key defaults to the public OneApp client identifier (Constants.PUBLIC_API_KEY),
        // which is not a credential and ships with the official Toyota app. Explicitly configured
        // keys take precedence, followed by the TOYOTA_API_KEY environment variable (for rotations),
        // and finally the built-in public key.
        _apiKey = !string.IsNullOrWhiteSpace(_settings.ApiKey) && _settings.ApiKey != Constants.PUBLIC_API_KEY
            ? _settings.ApiKey
            : Environment.GetEnvironmentVariable("TOYOTA_API_KEY") ?? string.Empty;

        if (string.IsNullOrWhiteSpace(_apiKey))
            _apiKey = Constants.PUBLIC_API_KEY; // NOSONAR: public OneApp client identifier, not a secret credential

        _handler = customHandler ?? new HttpClientHandler();

        // Configure the handler for this service
        _handler.AllowAutoRedirect = false; // Crucial
        _handler.UseCookies = true; // Crucial
        _handler.CookieContainer = _cookieContainer; // Link the container
        ApplySslValidation();

        _httpClient = new HttpClient(_handler)
        {
            BaseAddress = new Uri(_settings.ApiBaseUrl),
            Timeout = TimeSpan.FromSeconds(_timeoutInSeconds)
        };
    }

    private void ApplySslValidation()
    {
        _handler.ServerCertificateCustomValidationCallback = _bypassSslValidation
            ? HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            : null;
    }

    // Fluent configuration methods
    public IMyToyotaClient UseCredentials(string username, string password)
    {
        _username = username;
        _password = password;
        return this;
    }

    public IMyToyotaClient UseLogger(Action<string> logger)
    {
        _logger = logger;
        return this;
    }

    public IMyToyotaClient UseTimeout(int timeoutSeconds)
    {
        _timeoutInSeconds = timeoutSeconds;
        _httpClient.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
        return this;
    }

    public IMyToyotaClient UseBypassSslValidation(bool bypassSslValidation)
    {
        _bypassSslValidation = bypassSslValidation;
        ApplySslValidation();
        return this;
    }

    public IMyToyotaClient UseTokenCacheFilename(string tokenCacheFilename)
    {
        _tokenCacheFilename = tokenCacheFilename;
        return this;
    }

    public IMyToyotaClient UseTokenCaching(bool useTokenCaching)
    {
        _useTokenCaching = useTokenCaching;
        return this;
    }

    // Authentication methods
    public async Task<bool> LoginAsync(CancellationToken cancellationToken = default)
    {
        if (_useTokenCaching && File.Exists(_tokenCacheFilename))
        {
            var content = await File.ReadAllTextAsync(_tokenCacheFilename, cancellationToken);
            _tokenCache = JsonSerializer.Deserialize<TokenCacheItem>(content, _jsonOptions);
        }

        if (!IsTokenValid())
            await UpdateTokenAsync(cancellationToken);

        return _tokenCache is { access_token: not null };
    }

    private async Task UpdateTokenAsync(CancellationToken cancellationToken)
    {
        if (_tokenCache?.refresh_token != null)
        {
            try
            {
                await RefreshTokensAsync(cancellationToken);
                return;
            }
            catch (Exception ex)
            {
                _logger?.Invoke($"Failed to refresh token: {ex.Message}");
                // Fallback to full authentication
            }
        }

        await AuthenticateAsync(cancellationToken);
    }

    private async Task AuthenticateAsync(CancellationToken cancellationToken)
    {
        _logger?.Invoke("Authenticating with Toyota servers...");

        AuthenticationModel? data = null;
        AuthenticationModel2? tokenInfo = null;

        // Step 1: Initial Authentication Process
        // This loop mimics the logic from the working RestSharp example.
        // It is stateless and reacts to the callbacks received from the server in each iteration.
        for (int i = 0; i < 10; i++)
        {
            _logger?.Invoke($"Authentication attempt {i + 1}");

            var content = await SendAuthenticationRequestAsync(data, i, cancellationToken);

            try
            {
                // If the response contains the tokenId, we are done with this part.
                if (content.Contains("\"tokenId\""))
                {
                    tokenInfo = JsonSerializer.Deserialize<AuthenticationModel2>(content, _jsonOptions);
                    _logger?.Invoke("Authentication successful, received tokenId");
                    break; // Exit the loop
                }

                // Deserialize the response to handle the callbacks.
                data = JsonSerializer.Deserialize<AuthenticationModel>(content, _jsonOptions);

                if (data?.callbacks is null)
                {
                    _logger?.Invoke("Warning: Response contained no callbacks");
                    continue;
                }

                // Handle all callbacks received in this response.
                FillAuthenticationCallbacks(data.callbacks);
            }
            catch (JsonException jEx)
            {
                _logger?.Invoke($"JSON Deserialization error: {jEx.Message}");
                throw new InvalidOperationException("Could not deserialize authentication response (JSON error)", jEx);
            }
            catch (Exception ex)
            {
                _logger?.Invoke($"Authentication loop error: {ex.Message}");
                throw new InvalidOperationException("Could not process authentication response", ex);
            }
        }

        if (tokenInfo == null)
        {
            _logger?.Invoke("Failed to authenticate after 10 attempts");
            throw new InvalidOperationException("Could not authenticate with Toyota");
        }

        // Step 2: Authorization - CRITICAL: Must use tokenId as cookie
        var authenticationCode = await RunAuthorizationAsync(tokenInfo, cancellationToken);

        // Step 3: Get Access Token using the authentication code
        await GetAccessTokenAsync(authenticationCode, cancellationToken);

        _logger?.Invoke("Authentication completed successfully");
    }

    private async Task<string> SendAuthenticationRequestAsync(AuthenticationModel? data, int attempt, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, _settings.AuthenticateUrl);

        if (data is null)
        {
            // First request has an empty body
            request.Content = new StringContent(string.Empty, Encoding.UTF8, JsonMediaType);
            _logger?.Invoke("Sending initial empty content");
        }
        else
        {
            // Subsequent requests send the modified data object back
            var json = JsonSerializer.Serialize(data, _jsonOptions);
            _logger?.Invoke($"Sending data: {json.Length} bytes");
            request.Content = new StringContent(json, Encoding.UTF8, JsonMediaType);
        }

        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(JsonMediaType));

        var response = await _httpClient.SendAsync(request, cancellationToken);

        if (response.StatusCode != HttpStatusCode.OK)
        {
            var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
            _logger?.Invoke($"Authentication failed with status code: {response.StatusCode}. Response: {errorContent}");
            throw new InvalidOperationException($"Could not authenticate with Toyota server: {response.StatusCode}");
        }

        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        _logger?.Invoke($"Authentication response {attempt + 1} (first 200 chars): {content.Substring(0, Math.Min(content.Length, 200))}...");
        return content;
    }

    private void FillAuthenticationCallbacks(IEnumerable<Callback> callbacks)
    {
        // Handle all callbacks received in this response.
        foreach (var cb in callbacks)
        {
            FillCallbackInput(cb);
        }
    }

    private void FillCallbackInput(Callback callback)
    {
        if (IsCallbackType(callback, "NameCallback", "User Name"))
        {
            _logger?.Invoke("Found username prompt, providing username");
            SetFirstInput(callback, _username);
            return;
        }

        if (IsPasswordCallback(callback))
        {
            _logger?.Invoke("Found password prompt, providing password");
            SetFirstInput(callback, _password);
            return;
        }

        if (IsCallbackType(callback, "TextOutputCallback", "User Not Found"))
        {
            _logger?.Invoke("Authentication failed: User not found");
            throw new InvalidOperationException("Authentication Failed: User Not Found");
        }

        // For other callbacks like 'Market Locale', we don't need to do anything special,
        // just send them back in the next request.
        SetEmptyNullInput(callback);
    }

    private static bool IsCallbackType(Callback callback, string type, string expectedOutput) =>
        callback.type == type
        && string.Equals(callback.output?.FirstOrDefault()?.value?.ToString(), expectedOutput, StringComparison.Ordinal);

    private static bool IsPasswordCallback(Callback callback) =>
        callback.type == "PasswordCallback";

    private static void SetFirstInput(Callback callback, string? value)
    {
        if (callback.input?.Count > 0)
            callback.input[0].value = value;
    }

    private static void SetEmptyNullInput(Callback callback)
    {
        if (callback.input is { Count: > 0 } && callback.input[0].value is null)
            callback.input[0].value = ""; // Ensure value is not null
    }

private async Task<string> RunAuthorizationAsync(AuthenticationModel2 tokenInfo, CancellationToken cancellationToken)
    {
        var authorizeRequest = new HttpRequestMessage(HttpMethod.Get, _settings.AuthorizeUrl);
        authorizeRequest.Headers.Add("cookie", $"iPlanetDirectoryPro={tokenInfo.tokenId}");

        _logger?.Invoke("Sending authorization request with cookie...");
        var authorizeResponse = await _httpClient.SendAsync(authorizeRequest, cancellationToken);

        // Check for both 302 Found (normal redirect) and 200 OK
        if (authorizeResponse.StatusCode != HttpStatusCode.Found &&
            authorizeResponse.StatusCode != HttpStatusCode.OK)
        {
            _logger?.Invoke($"Authorization failed with status code: {authorizeResponse.StatusCode}");
            throw new InvalidOperationException($"Authorization failed. Response: {authorizeResponse.StatusCode}");
        }

        _logger?.Invoke($"Authorization response: {authorizeResponse.StatusCode}");

        // Extract the authentication code from the Location header
        string? authenticationCode = null;

        if (authorizeResponse.Headers.Location != null)
        {
            var locationString = authorizeResponse.Headers.Location.ToString();
            _logger?.Invoke($"Redirect URL: {locationString}");

            // Method 1: Direct string search (very reliable)
            authenticationCode = ExtractCodeWithDirectSearch(locationString);

            // Method 2: Full manual query string parsing
            authenticationCode ??= ExtractCodeWithManualQueryParsing(locationString);
        }
        else
        {
            _logger?.Invoke("Warning: No Location header found in authorization response");
            foreach (var header in authorizeResponse.Headers)
            {
                _logger?.Invoke($"Header: {header.Key} = {string.Join(", ", header.Value)}");
            }
        }

        if (string.IsNullOrEmpty(authenticationCode))
        {
            _logger?.Invoke("Failed to extract authentication code");
            throw new InvalidOperationException("Could not retrieve the authentication code from Authorize URL");
        }

        return authenticationCode;
    }

    private string? ExtractCodeWithDirectSearch(string locationString)
    {
        var codeIndex = locationString.IndexOf("?code=", StringComparison.Ordinal);
        if (codeIndex < 0)
            return null;

        var afterCode = locationString.Substring(codeIndex + 6); // "?code=".Length = 6
        var endIndex = afterCode.IndexOf('&');
        var authenticationCode = endIndex >= 0 ? afterCode.Substring(0, endIndex) : afterCode;
        _logger?.Invoke($"Extracted code using direct string search: {authenticationCode.Substring(0, Math.Min(authenticationCode.Length, 10))}...");
        return authenticationCode;
    }

    private string? ExtractCodeWithManualQueryParsing(string locationString)
    {
        var queryIndex = locationString.IndexOf('?');
        if (queryIndex < 0)
            return null;

        var queryString = locationString.Substring(queryIndex + 1);
        var pairs = queryString.Split('&');
        foreach (var pair in pairs)
        {
            var parts = pair.Split('=');
            if (parts.Length == 2 && parts[0] == "code")
            {
                _logger?.Invoke($"Extracted code using manual query parsing: {parts[1].Substring(0, Math.Min(parts[1].Length, 10))}...");
                return parts[1];
            }
        }

        return null;
    }
private async Task GetAccessTokenAsync(string authenticationCode, CancellationToken cancellationToken)
    {
        var tokenRequest = new HttpRequestMessage(HttpMethod.Post, _settings.AccessTokenUrl);
        tokenRequest.Headers.Add("authorization", "basic b25lYXBwOm9uZWFwcA=="); // "oneapp:oneapp" in base64

        var tokenRequestData = new Dictionary<string, string>
        {
            ["client_id"] = "oneapp",
            ["code"] = authenticationCode,
            ["redirect_uri"] = "com.toyota.oneapp:/oauth2Callback",
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = "plain"
        };

        // Use FormUrlEncodedContent for proper encoding
        tokenRequest.Content = new FormUrlEncodedContent(tokenRequestData);

        _logger?.Invoke("Requesting access token...");
        var tokenResponse = await _httpClient.SendAsync(tokenRequest, cancellationToken);

        if (tokenResponse.StatusCode != HttpStatusCode.OK)
        {
            var errorContent = await tokenResponse.Content.ReadAsStringAsync(cancellationToken);
            _logger?.Invoke($"Token request failed: {tokenResponse.StatusCode}, Content: {errorContent}");
            throw new InvalidOperationException($"Could not retrieve access token: {tokenResponse.StatusCode}");
        }

        var tokenResponseContent = await tokenResponse.Content.ReadAsStringAsync(cancellationToken);

        if (string.IsNullOrEmpty(tokenResponseContent))
        {
            _logger?.Invoke("Token response was empty");
            throw new InvalidOperationException("Empty response from access token URL");
        }

        var accessTokenData = ParseTokenResponse(tokenResponseContent);
        await UpdateTokensAsync(accessTokenData, cancellationToken);
    }

    private AccessTokenEndpointResponse ParseTokenResponse(string tokenResponseContent)
    {
        try
        {
            var accessTokenData = JsonSerializer.Deserialize<AccessTokenEndpointResponse>(tokenResponseContent, _jsonOptions);

            if (accessTokenData == null)
            {
                _logger?.Invoke("Failed to deserialize token response");
                throw new InvalidOperationException("Could not deserialize access token response");
            }

            if (string.IsNullOrEmpty(accessTokenData.access_token) ||
                string.IsNullOrEmpty(accessTokenData.id_token) ||
                string.IsNullOrEmpty(accessTokenData.refresh_token) ||
                accessTokenData.expires_in == 0)
            {
                _logger?.Invoke("Token response missing required data");
                throw new InvalidOperationException("Incomplete data in access token response");
            }

            _logger?.Invoke($"Successfully received tokens: access_token={accessTokenData.access_token.Substring(0, Math.Min(accessTokenData.access_token.Length, 10))}..., expires_in={accessTokenData.expires_in}");
            return accessTokenData;
        }
        catch (JsonException jEx)
        {
            _logger?.Invoke($"JSON Deserialization error in token response: {jEx.Message}");
            throw new InvalidOperationException("Could not deserialize access token response (JSON error)", jEx);
        }
        catch (Exception ex)
        {
            _logger?.Invoke($"Error processing token response: {ex.Message}");
            throw new InvalidOperationException("Could not process access token response", ex);
        }
    }
    private async Task RefreshTokensAsync(CancellationToken cancellationToken)
    {
        _logger?.Invoke("Refreshing tokens");

        // Now using the shared _httpClient
        using var request = new HttpRequestMessage(HttpMethod.Post, _settings.AccessTokenUrl);
        // Use lowercase "basic" to match the RestSharp implementation
        request.Headers.Add("authorization", "basic b25lYXBwOm9uZWFwcA==");

        var tokenRequestData = new Dictionary<string, string>
        {
            ["client_id"] = "oneapp",
            ["redirect_uri"] = "com.toyota.oneapp:/oauth2Callback",
            ["grant_type"] = "refresh_token",
            ["code_verifier"] = "plain",
            ["refresh_token"] = _tokenCache?.refresh_token ?? ""
        };

        // Match RestSharp's exact approach by first converting to string
        var formString = await new FormUrlEncodedContent(tokenRequestData).ReadAsStringAsync(cancellationToken);
        request.Content = new StringContent(formString, Encoding.UTF8, "application/x-www-form-urlencoded");

        var response = await _httpClient.SendAsync(request, cancellationToken);

        // Match RestSharp's specific status code check
        if (response.StatusCode != HttpStatusCode.OK)
        {
            var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
            _logger?.Invoke($"Token refresh failed: {response.StatusCode}, Content: {errorContent}");
            throw new InvalidOperationException($"Could not refresh token: {response.StatusCode}");
        }

        var responseContent = await response.Content.ReadAsStringAsync(cancellationToken);
        var tokenData = JsonSerializer.Deserialize<AccessTokenEndpointResponse>(responseContent, _jsonOptions);

        if (tokenData is null)
            throw new InvalidOperationException("Failed to deserialize token refresh response");

        await UpdateTokensAsync(tokenData, cancellationToken);
        _logger?.Invoke("Token refresh successful");
    }

    private async Task UpdateTokensAsync(AccessTokenEndpointResponse data, CancellationToken cancellationToken)
    {
        var handler = new JwtSecurityTokenHandler();
        var jwtToken = handler.ReadJwtToken(data.id_token);
        var uuid = jwtToken.Claims.FirstOrDefault(claim => claim.Type == "uuid")?.Value;

        if (string.IsNullOrEmpty(uuid))
            throw new InvalidOperationException("Could not extract UUID from token");

        var tokenExpirationTime = DateTime.UtcNow.AddSeconds(data.expires_in);

        _tokenCache = new TokenCacheItem
        {
            access_token = data.access_token,
            refresh_token = data.refresh_token,
            uuid = uuid,
            expiration = tokenExpirationTime,
            username = _username
        };

        if (_useTokenCaching)
        {
            var json = JsonSerializer.Serialize(_tokenCache, _jsonOptions);
            await File.WriteAllTextAsync(_tokenCacheFilename, json, cancellationToken);
        }
    }

    private bool IsTokenValid() =>
        _tokenCache is { access_token: not null } && _tokenCache.expiration > DateTime.UtcNow;

    // Request building methods

    /// <summary>
    /// Builds the outgoing request with every header Toyota's gateway requires.
    /// </summary>
    /// <remarks>
    /// Internal (rather than private) so the offline test suite can assert the header set;
    /// a missing header is only answered with a generic <c>403 Forbidden</c>, which is hard to
    /// diagnose in production (see issue #1).
    /// </remarks>
    internal HttpRequestMessage CreateRequest(HttpMethod method, string endpoint, string? vin = null)
    {
        // Ensure we're using the full URL like RestSharp does
        var fullUrl = endpoint.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? endpoint
            : $"{_settings.ApiBaseUrl}{endpoint}";
        var request = new HttpRequestMessage(method, fullUrl);

        var uuid4 = Guid.NewGuid().ToString("D").ToUpperInvariant();

        // Add the API key headers. The client resolves a key either from explicit settings, the
        // TOYOTA_API_KEY environment variable, or the built-in public OneApp key, so this branch
        // only triggers when an application explicitly configured an empty key.
        if (string.IsNullOrEmpty(_apiKey))
        {
            throw new InvalidOperationException(
                "No Toyota API key configured. Set the 'ToyotaApi:ApiKey' option or the 'TOYOTA_API_KEY' environment variable.");
        }

        request.Headers.Add("x-api-key", _apiKey);
        request.Headers.Add("API_KEY", _apiKey);

        if (_tokenCache is not null)
        {
            request.Headers.Add("x-guid", _tokenCache.uuid);
            request.Headers.Add("guid", _tokenCache.uuid);
            request.Headers.Add("x-client-ref", GenerateHmacSha256(_settings.ClientVersion, _tokenCache.uuid ?? ""));
        }

        request.Headers.Add("x-correlationid", uuid4);
        // The gateway also validates the request timestamp and the platform name: since 2026-12-16 a
        // request without x-osname is answered with 403 {"detailedDescription":"Missing required field: x-osname"}.
        request.Headers.Add("datetime", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
        request.Headers.Add("x-appversion", _settings.ClientVersion);
        request.Headers.Add("x-osname", _settings.OsName);
        request.Headers.Add("x-region", _settings.Region);
        // x-user-region mirrors x-region; remote-service calls (climate, charging) reject the request
        // with CTP-GENERIC-40017 "Missing header x-user-region" without it.
        request.Headers.Add("x-user-region", _settings.Region);

        if (_tokenCache?.access_token is not null)
        {
            request.Headers.Add("authorization", $"Bearer {_tokenCache.access_token}");
        }

        request.Headers.Add("x-channel", "ONEAPP");
        request.Headers.Add("x-brand", _settings.Brand);
        request.Headers.Add("user-agent", "okhttp/4.10.0"); // Ensure this exactly matches RestSharp's user-agent

        if (vin is not null)
            request.Headers.Add("vin", vin);

        return request;
    }

    private static string GenerateHmacSha256(string key, string message)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(key));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(message));
        return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
    }

    private Task<T?> SendRequestAsync<T>(HttpMethod method, string endpoint, string? vin = null, CancellationToken cancellationToken = default) =>
        SendCoreAsync<T>(method, endpoint, vin, content: null, cancellationToken);

    private Task<T?> SendRequestWithBodyAsync<T>(HttpMethod method, string endpoint, object body, string? vin = null, CancellationToken cancellationToken = default)
    {
        var json = JsonSerializer.Serialize(body, _requestJsonOptions);
        return SendCoreAsync<T>(method, endpoint, vin, new StringContent(json, Encoding.UTF8, JsonMediaType), cancellationToken);
    }

    private async Task<T?> SendCoreAsync<T>(HttpMethod method, string endpoint, string? vin, HttpContent? content, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(method, endpoint, vin);

        if (content is null && method == HttpMethod.Post)
        {
            // The Toyota API expects a JSON body (even an empty one) on POST requests.
            content = new StringContent(string.Empty, Encoding.UTF8, JsonMediaType);
        }
        request.Content = content;

        using var response = await _httpClient.SendAsync(request, cancellationToken);

        if (response.StatusCode != HttpStatusCode.OK && response.StatusCode != HttpStatusCode.Found)
        {
            var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
            _logger?.Invoke($"API {method} request failed: {response.StatusCode}, Content: {errorContent}");
            throw new InvalidOperationException($"Could not retrieve information from Toyota API: {response.StatusCode}");
        }

        var responseContent = await response.Content.ReadAsStringAsync(cancellationToken);
        return JsonSerializer.Deserialize<T>(responseContent, _jsonOptions);
    }

    // Public API methods

    /// <inheritdoc />
    public Task<VehiclesModel?> GetVehiclesAsync(CancellationToken cancellationToken = default) =>
        SendRequestAsync<VehiclesModel>(HttpMethod.Get, _settings.VehicleGuidEndpoint, null, cancellationToken);

    /// <inheritdoc />
    public Task<ElectricResponseModel?> GetElectricAsync(string vin, CancellationToken cancellationToken = default) =>
        SendRequestAsync<ElectricResponseModel>(HttpMethod.Get, _settings.VehicleGlobalRemoteElectricStatusEndpoint, vin, cancellationToken);

    /// <inheritdoc />
    public Task<RealtimeStatus?> GetElectricRealtimeStatusAsync(string vin, CancellationToken cancellationToken = default) =>
        SendRequestAsync<RealtimeStatus>(HttpMethod.Post, _settings.VehicleGlobalRemoteElectricRealtimeStatusEndpoint, vin, cancellationToken);

    /// <inheritdoc />
    public Task<LocationResponseModel?> GetLocationAsync(string vin, CancellationToken cancellationToken = default) =>
        SendRequestAsync<LocationResponseModel>(HttpMethod.Get, _settings.VehicleLocationEndpoint, vin, cancellationToken);

    /// <inheritdoc />
    public Task<HealthStatusResponseModel?> GetHealthStatusAsync(string vin, CancellationToken cancellationToken = default) =>
        SendRequestAsync<HealthStatusResponseModel>(HttpMethod.Get, _settings.VehicleHealthStatusEndpoint, vin, cancellationToken);

    /// <inheritdoc />
    public Task<TelemetryStatusResponseModel?> GetTelemetryStatusAsync(string vin, CancellationToken cancellationToken = default) =>
        SendRequestAsync<TelemetryStatusResponseModel>(HttpMethod.Get, _settings.VehicleTelemetryEndpoint, vin, cancellationToken);

    /// <inheritdoc />
    public Task<NotificationsResponseModel?> GetNotificationsAsync(string vin, CancellationToken cancellationToken = default) =>
        SendRequestAsync<NotificationsResponseModel>(HttpMethod.Get, _settings.VehicleNotificationHistoryEndpoint, vin, cancellationToken);

    /// <inheritdoc />
    public Task<RemoteStatusResponseModel?> GetRemoteStatusAsync(string vin, CancellationToken cancellationToken = default) =>
        SendRequestAsync<RemoteStatusResponseModel>(HttpMethod.Get, _settings.VehicleGlobalRemoteStatusEndpoint, vin, cancellationToken);

    /// <inheritdoc />
    public Task<RemoteStatusRefreshResponseModel?> RefreshRemoteStatusAsync(string vin, CancellationToken cancellationToken = default) =>
        SendRequestAsync<RemoteStatusRefreshResponseModel>(HttpMethod.Post, _settings.VehicleRemoteStatusRefreshEndpoint, vin, cancellationToken);

    /// <inheritdoc />
    public Task<ServiceHistoryResponseModel?> GetServiceHistoryAsync(string vin, CancellationToken cancellationToken = default) =>
        SendRequestAsync<ServiceHistoryResponseModel>(HttpMethod.Get, _settings.VehicleServiceHistoryEndpoint, vin, cancellationToken);

    // --- Trips ---

    /// <inheritdoc />
    public async Task<TripsResponseModel?> GetTripsAsync(string vin, DateOnly from, DateOnly to, TripQueryOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new TripQueryOptions();

        var endpoint = _settings.VehicleTripsEndpoint
            .Replace("{from_date}", from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            .Replace("{to_date}", to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            .Replace("{route}", options.Route.ToString().ToLowerInvariant())
            .Replace("{summary}", options.Summary.ToString().ToLowerInvariant())
            .Replace("{limit}", options.Limit.ToString(CultureInfo.InvariantCulture))
            .Replace("{offset}", options.Offset.ToString(CultureInfo.InvariantCulture));

        var response = await SendRequestAsync<TripsResponseModel>(HttpMethod.Get, endpoint, vin, cancellationToken).ConfigureAwait(false);

        // Since 2026-09-30 the list endpoint ignores `route` and never returns the GPS track, so a
        // caller that asked for routes gets them from the per-trip detail endpoint instead.
        if (!options.Route || response?.payload?.trips is not { Count: > 0 } trips)
        {
            return response;
        }

        foreach (var trip in trips)
        {
            if (string.IsNullOrWhiteSpace(trip.id) || trip.route is { Count: > 0 })
            {
                continue;
            }

            var detail = await GetTripDetailAsync(vin, trip.id, cancellationToken).ConfigureAwait(false);
            if (detail?.payload?.route is { Count: > 0 } route)
            {
                trip.route = route;
            }
        }

        return response;
    }

    /// <inheritdoc />
    public Task<TripDetailResponseModel?> GetTripDetailAsync(string vin, string tripId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tripId);

        var endpoint = _settings.VehicleTripDetailEndpoint.Replace(
            "{trip_id}",
            Uri.EscapeDataString(tripId),
            StringComparison.Ordinal);

        return SendRequestAsync<TripDetailResponseModel>(HttpMethod.Get, endpoint, vin, cancellationToken);
    }

    // --- Climate Control ---

    /// <inheritdoc />
    public Task<ClimateSettingsResponseModel?> GetClimateSettingsAsync(string vin, CancellationToken cancellationToken = default) =>
        SendRequestAsync<ClimateSettingsResponseModel>(HttpMethod.Get, _settings.VehicleClimateSettingsEndpoint, vin, cancellationToken);

    /// <inheritdoc />
    public Task<ClimateStatusResponseModel?> GetClimateStatusAsync(string vin, CancellationToken cancellationToken = default) =>
        SendRequestAsync<ClimateStatusResponseModel>(HttpMethod.Get, _settings.VehicleClimateStatusEndpoint, vin, cancellationToken);

    /// <inheritdoc />
    public Task<ClimateControlResponseModel?> RefreshClimateStatusAsync(string vin, CancellationToken cancellationToken = default) =>
        SendRequestAsync<ClimateControlResponseModel>(HttpMethod.Post, _settings.VehicleClimateStatusRefreshEndpoint, vin, cancellationToken);

    /// <inheritdoc />
    public Task<ClimateControlResponseModel?> StartClimateControlAsync(string vin, CancellationToken cancellationToken = default) =>
        SendRequestWithBodyAsync<ClimateControlResponseModel>(HttpMethod.Post, _settings.VehicleClimateControlEndpoint, new { command = "start" }, vin, cancellationToken);

    /// <inheritdoc />
    public Task<ClimateControlResponseModel?> StartClimateControlAsync(string vin, ClimateControlSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var body = new
        {
            command = "start",
            duration = settings.duration,
            temperature = settings.temperature.HasValue
                ? new { value = settings.temperature.Value, unit = settings.temperatureUnit }
                : null,
            heatingOptions = settings.heatingOptions,
            seatOptions = settings.seatOptions,
            saveSettings = settings.saveSettings
        };

        return SendRequestWithBodyAsync<ClimateControlResponseModel>(
            HttpMethod.Post, _settings.VehicleClimateControlEndpoint, body, vin, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ClimateControlResponseModel?> StopClimateControlAsync(string vin, CancellationToken cancellationToken = default) =>
        SendRequestWithBodyAsync<ClimateControlResponseModel>(HttpMethod.Post, _settings.VehicleClimateControlEndpoint, new { command = "stop" }, vin, cancellationToken);

    // --- Remote Commands ---

    /// <inheritdoc />
    public Task<RemoteCommandResponseModel?> SendRemoteCommandAsync(string vin, RemoteCommandType command, CancellationToken cancellationToken = default) =>
        SendRequestWithBodyAsync<RemoteCommandResponseModel>(HttpMethod.Post, _settings.VehicleCommandEndpoint, new { command = command.ToString() }, vin, cancellationToken);

    // --- Charging Commands ---

    /// <inheritdoc />
    public Task<ElectricCommandResponseModel?> SendChargingCommandAsync(
        string vin,
        ElectricChargeCommandType command,
        ReservationCharge? reservationCharge = null,
        CancellationToken cancellationToken = default)
    {
        var body = new
        {
            command = ToChargeCommandWire(command),
            reservationCharge
        };

        return SendRequestWithBodyAsync<ElectricCommandResponseModel>(
            HttpMethod.Post, _settings.VehicleGlobalRemoteElectricControlEndpoint, body, vin, cancellationToken);
    }

    private static string ToChargeCommandWire(ElectricChargeCommandType command) =>
        command switch
        {
            ElectricChargeCommandType.ChargeNow => "CHARGE_NOW",
            ElectricChargeCommandType.ReserveCharge => "RESERVE_CHARGE",
            ElectricChargeCommandType.SetChargingTime => "SET_CHARGING_TIME",
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Unknown charging command.")
        };

    // --- Driving Telemetry Monitor ---

    /// <inheritdoc />
    public async Task MonitorDrivingTelemetryAsync(
        string vin,
        Func<DrivingTelemetrySnapshot, Task> onUpdate,
        DrivingTelemetryOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onUpdate);
        options ??= new DrivingTelemetryOptions();

        double? previousOdometer = null;
        var mode = VehicleDriveMode.Unknown;

        while (!cancellationToken.IsCancellationRequested)
        {
            // Cached reads only: none of these endpoints wake the vehicle, so a parked & unplugged
            // car (12V battery) is never forced to power up its modem.
            var electricPayload = (await SendRequestAsync<ElectricResponseModel>(
                HttpMethod.Get, _settings.VehicleGlobalRemoteElectricStatusEndpoint, vin, cancellationToken))?.payload;

            var telemetry = await SendRequestAsync<TelemetryStatusResponseModel>(
                HttpMethod.Get, _settings.VehicleTelemetryEndpoint, vin, cancellationToken);
            double? odometer = ToRangeDouble(telemetry?.payload?.odometer?.value);

            var isCharging = IsCharging(electricPayload?.chargingStatus);
            mode = DetermineDriveMode(mode, previousOdometer, odometer, isCharging);
            previousOdometer = odometer;

            await TryWakeWhileDrivingAsync(mode, options, vin, cancellationToken);

            var location = await TryReadVehicleLocationAsync(vin, cancellationToken);
            var snapshot = BuildTelemetrySnapshot(electricPayload, telemetry, location, mode);

            await onUpdate(snapshot);

            // Adaptive cadence (see DrivingTelemetryOptions for the 12V-battery rationale).
            var interval = mode switch
            {
                VehicleDriveMode.Driving => options.PollingIntervalWhileDriving,
                VehicleDriveMode.Charging => options.PollingIntervalWhileCharging,
                _ => options.PollingIntervalWhileParked
            };

            await Task.Delay(interval, cancellationToken);
        }
    }

    private static VehicleDriveMode DetermineDriveMode(
        VehicleDriveMode currentMode,
        double? previousOdometer,
        double? odometer,
        bool isCharging)
    {
        if (odometer is not null && previousOdometer is not null && Math.Abs(odometer.Value - previousOdometer.Value) > 0.001)
            return VehicleDriveMode.Driving;
        if (isCharging)
            return VehicleDriveMode.Charging;
        if (previousOdometer is not null && odometer is not null)
            return VehicleDriveMode.Parked;

        return currentMode;
    }

    private async Task TryWakeWhileDrivingAsync(
        VehicleDriveMode mode,
        DrivingTelemetryOptions options,
        string vin,
        CancellationToken cancellationToken)
    {
        // Wake only while moving and only when explicitly requested; waking uses the 12V battery.
        if (mode != VehicleDriveMode.Driving || !options.WakeVehicleWhileDriving)
            return;

        try
        {
            await RefreshRemoteStatusAsync(vin, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger?.Invoke($"Driving-telemetry wake failed (continuing): {ex.Message}");
        }
    }

    private async Task<VehicleLocation?> TryReadVehicleLocationAsync(string vin, CancellationToken cancellationToken)
    {
        try
        {
            var location = await SendRequestAsync<LocationResponseModel>(
                HttpMethod.Get, _settings.VehicleLocationEndpoint, vin, cancellationToken);
            return location?.payload?.vehicleLocation;
        }
        catch (Exception ex)
        {
            _logger?.Invoke($"Driving-telemetry location read failed (continuing): {ex.Message}");
            return null;
        }
    }

    private static DrivingTelemetrySnapshot BuildTelemetrySnapshot(
        ElectricPayload? electricPayload,
        TelemetryStatusResponseModel? telemetry,
        VehicleLocation? location,
        VehicleDriveMode mode)
    {
        return new DrivingTelemetrySnapshot
        {
            Mode = mode,
            BatteryLevelPercent = electricPayload?.batteryLevel,
            Range = electricPayload?.evRange,
            RangeWithAc = electricPayload?.evRangeWithAc,
            ChargingStatus = electricPayload?.chargingStatus,
            LastUpdateTimestamp = electricPayload?.lastUpdateTimestamp,
            Location = location,
            Odometer = telemetry?.payload?.odometer,
            CapturedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    private static bool IsCharging(string? chargingStatus) =>
        !string.IsNullOrWhiteSpace(chargingStatus)
        && chargingStatus.Contains("charging", StringComparison.OrdinalIgnoreCase)
        && !chargingStatus.Contains("not", StringComparison.OrdinalIgnoreCase)
        && !chargingStatus.Contains("complete", StringComparison.OrdinalIgnoreCase);

    private static double? ToRangeDouble(object? value) => value switch
    {
        byte b => b,
        short s16 => s16,
        int i => i,
        long l => l,
        float f => f,
        double d => d,
        decimal m => (double)m,
        string str when double.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null
    };
    // --- Lock Status ---

    /// <inheritdoc />
    public async Task<LockStatusResponseModel?> GetLockStatusAsync(string vin, CancellationToken cancellationToken = default)
    {
        // Toyota retired the dedicated /v1/global/remote/lock-status route (SigV4-fenced, APIGW-403).
        // Door lock/open states are now read from the migrated /v1/vehicle/status payload and mapped
        // onto the existing LockStatusResponseModel contract.
        var status = await SendRequestAsync<RemoteStatusResponseModel>(HttpMethod.Get, _settings.VehicleLockStatusEndpoint, vin, cancellationToken);
        var statusPayload = status?.payload;

        if (statusPayload is null)
            return null;

        var doorEntries = new[]
        {
            ("driver", statusPayload.doors?.driver),
            ("passenger", statusPayload.doors?.passenger),
            ("rearLeft", statusPayload.doors?.rearLeft),
            ("rearRight", statusPayload.doors?.rearRight),
            ("rearBack", statusPayload.doors?.rearBack),
            ("hood", statusPayload.doors?.hood)
        };

        var doors = new List<DoorLockStatus>(doorEntries.Length);
        foreach (var (name, door) in doorEntries)
        {
            if (door is not null)
            {
                doors.Add(new DoorLockStatus
                {
                    door = name,
                    lockState = door.lockStatus?.status,
                    openState = door.openStatus?.status
                });
            }
        }

        string? overallLockState = null;
        if (doors.Count > 0)
        {
            var allDoorsLocked = doors.All(d => string.Equals(d.lockState, "locked", StringComparison.OrdinalIgnoreCase));
            overallLockState = allDoorsLocked ? "locked" : "unlocked";
        }

        return new LockStatusResponseModel
        {
            payload = new LockStatusPayload
            {
                overallLockState = overallLockState,
                lastUpdated = statusPayload.lastUpdateTimestamp,
                doors = doors
            }
        };
    }
}

