using System.Globalization;
using Microsoft.Extensions.Options;
using SharpToyotaClient.Dashboard.Services;
using SharpToyotaClient.Dashboard.Services.Weather;

namespace SharpToyotaClient.Dashboard.Data;

/// <summary>Effective ambient-temperature configuration, combining Settings and the environment.</summary>
/// <param name="Provider">Selected provider key, or <c>off</c>.</param>
/// <param name="Latitude">Fixed latitude when the car's own position must not be used.</param>
/// <param name="Longitude">Fixed longitude when the car's own position must not be used.</param>
/// <param name="CacheMinutes">Minutes between two lookups per vehicle.</param>
/// <param name="HasApiKey">True when an API key is stored.</param>
public sealed record WeatherSettings(
    string Provider,
    double? Latitude,
    double? Longitude,
    int CacheMinutes,
    bool HasApiKey)
{
    /// <summary>True when a provider is selected.</summary>
    public bool IsEnabled => WeatherProviders.Normalize(Provider) is not null;
}

/// <summary>Values the Settings screen saves for the ambient-temperature probe.</summary>
/// <param name="Provider">Selected provider key, or <c>off</c>.</param>
/// <param name="Latitude">Fixed latitude, or <see langword="null"/> to follow the car.</param>
/// <param name="Longitude">Fixed longitude, or <see langword="null"/> to follow the car.</param>
/// <param name="CacheMinutes">Minutes between two lookups per vehicle.</param>
public sealed record WeatherSettingsInput(
    string Provider,
    double? Latitude,
    double? Longitude,
    int CacheMinutes);

/// <summary>
/// Resolves the ambient-temperature provider: values saved in <c>app_settings</c> win, then the
/// container/add-on configuration, then the default (<c>off</c>).
/// </summary>
/// <remarks>
/// Keys:
/// <list type="bullet">
/// <item><c>weather.provider</c> — canonical provider key or <c>off</c></item>
/// <item><c>weather.latitude</c> / <c>weather.longitude</c> — fixed position instead of the car's</item>
/// <item><c>weather.cache_minutes</c> — throttle per vehicle</item>
/// </list>
/// The OpenWeatherMap key lives in the encrypted secret store under
/// <c>weather.openweathermap.apikey</c>, never in plain settings.
/// </remarks>
public sealed class WeatherSettingsProvider(
    SettingsRepository settings,
    SecretStore secrets,
    IOptions<DashboardOptions> options)
{
    /// <summary>Key of the selected provider.</summary>
    public const string ProviderKey = "weather.provider";

    /// <summary>Key of the optional fixed latitude.</summary>
    public const string LatitudeKey = "weather.latitude";

    /// <summary>Key of the optional fixed longitude.</summary>
    public const string LongitudeKey = "weather.longitude";

    /// <summary>Key of the cache window in minutes.</summary>
    public const string CacheMinutesKey = "weather.cache_minutes";

    /// <summary>Secret name that holds the API key of a provider.</summary>
    /// <param name="provider">Canonical provider key, e.g. <c>knmi</c> or <c>openweathermap</c>.</param>
    public static string ApiKeySecret(string provider) =>
        $"weather.apikey.{WeatherProviders.Normalize(provider) ?? provider.Trim().ToLowerInvariant()}";

    /// <summary>Returns the effective configuration.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<WeatherSettings> GetAsync(CancellationToken cancellationToken = default)
    {
        var provider = FirstNonEmpty(
            await settings.GetAsync(ProviderKey, cancellationToken).ConfigureAwait(false),
            options.Value.WeatherProvider) ?? WeatherProviders.Off;

        var latitude = ParseDouble(await settings.GetAsync(LatitudeKey, cancellationToken).ConfigureAwait(false))
            ?? options.Value.WeatherLatitude;
        var longitude = ParseDouble(await settings.GetAsync(LongitudeKey, cancellationToken).ConfigureAwait(false))
            ?? options.Value.WeatherLongitude;
        var cacheMinutes = ParseInt(await settings.GetAsync(CacheMinutesKey, cancellationToken).ConfigureAwait(false))
            ?? options.Value.WeatherCacheMinutes;

        var hasPosition = WeatherProbe.IsPlausible(latitude, longitude);

        return new WeatherSettings(
            provider.Trim(),
            hasPosition ? latitude : null,
            hasPosition ? longitude : null,
            Math.Clamp(cacheMinutes, WeatherProbe.MinCacheMinutes, WeatherProbe.MaxCacheMinutes),
            await HasApiKeyAsync(provider, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Stores the picked provider, fixed position and cache window.</summary>
    /// <param name="input">Values from the Settings screen.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task SaveAsync(WeatherSettingsInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        await SetOrClearAsync(ProviderKey, input.Provider, cancellationToken).ConfigureAwait(false);

        var hasPosition = WeatherProbe.IsPlausible(input.Latitude, input.Longitude);
        await SetOrClearAsync(LatitudeKey, hasPosition ? Format(input.Latitude) : null, cancellationToken)
            .ConfigureAwait(false);
        await SetOrClearAsync(LongitudeKey, hasPosition ? Format(input.Longitude) : null, cancellationToken)
            .ConfigureAwait(false);
        await SetOrClearAsync(
            CacheMinutesKey,
            Math.Clamp(input.CacheMinutes, WeatherProbe.MinCacheMinutes, WeatherProbe.MaxCacheMinutes)
                .ToString(CultureInfo.InvariantCulture),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns the stored API key of a provider, or <see langword="null"/>.</summary>
    /// <param name="provider">Canonical provider key.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<string?> GetApiKeyAsync(string provider, CancellationToken cancellationToken = default) =>
        secrets.GetAsync(ApiKeySecret(provider), cancellationToken);

    /// <summary>Stores (or removes, when empty) the API key of a provider.</summary>
    /// <param name="provider">Canonical provider key.</param>
    /// <param name="apiKey">Plain key from the Settings screen; empty removes it.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task SetApiKeyAsync(string provider, string? apiKey, CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(apiKey)
            ? secrets.RemoveAsync(ApiKeySecret(provider), cancellationToken)
            : secrets.SetAsync(ApiKeySecret(provider), apiKey.Trim(), cancellationToken);

    /// <summary>True when the provider has an API key stored.</summary>
    /// <param name="provider">Canonical provider key.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<bool> HasApiKeyAsync(string provider, CancellationToken cancellationToken = default) =>
        !string.IsNullOrWhiteSpace(await GetApiKeyAsync(provider, cancellationToken).ConfigureAwait(false));

    private Task SetOrClearAsync(string key, string? value, CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(value)
            ? settings.RemoveAsync(key, cancellationToken)
            : settings.SetAsync(key, value.Trim(), cancellationToken);

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private static string Format(double? value) =>
        value?.ToString("0.####", CultureInfo.InvariantCulture) ?? string.Empty;

    private static double? ParseDouble(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;

    private static int? ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
}
