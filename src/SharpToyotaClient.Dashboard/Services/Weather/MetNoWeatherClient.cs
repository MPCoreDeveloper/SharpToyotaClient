using System.Globalization;
using System.Text.Json;

namespace SharpToyotaClient.Dashboard.Services.Weather;

/// <summary>
/// Reads the current air temperature from MET Norway (<c>api.met.no</c>), the Norwegian
/// Meteorological Institute.
/// </summary>
/// <remarks>
/// Free and keyless, but their terms require a descriptive <c>User-Agent</c> with a contact URL, which
/// is why this client always sends one. Global coverage.
/// </remarks>
public sealed class MetNoWeatherClient(
    HttpClient httpClient,
    ILogger<MetNoWeatherClient>? logger = null,
    string? baseUrl = null) : WeatherClientBase(httpClient, logger)
{
    /// <summary>Public MET Norway endpoint used when no override is configured.</summary>
    public const string DefaultBaseUrl = "https://api.met.no/weatherapi/locationforecast/2.0/compact"; // NOSONAR: public keyless API base URL, overridable

    /// <summary>
    /// User-Agent required by the MET Norway terms of service.
    /// </summary>
    /// <remarks>
    /// Deliberately a single space-free token: .NET parses <c>User-Agent</c> into a product/version
    /// value and silently drops a trailing <c>(comment)</c>, so the contact URL is appended to the
    /// product token instead. It still identifies the app and a reachable contact.
    /// </remarks>
    public const string UserAgent = "SharpToyotaDashboard/1.4+https://github.com/MPCoreDeveloper/SharpToyotaClient";

    private readonly string _baseUrl = string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.Trim();

    /// <inheritdoc />
    public override string Name => WeatherProviders.MetNo;

    /// <inheritdoc />
    protected override Uri BuildRequestUri(double latitude, double longitude)
    {
        var separator = _baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';

        return new Uri(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{_baseUrl}{separator}lat={latitude:0.##}&lon={longitude:0.##}"),
            UriKind.Absolute);
    }

    /// <inheritdoc />
    protected override void ConfigureRequest(HttpRequestMessage request)
    {
        // Raw value (not the typed parser): the token has no spaces, so it survives as-is and the
        // contact URL in it reaches MET Norway, which their terms require.
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
    }

    /// <inheritdoc />
    protected override double ReadTemperature(JsonElement root)
    {
        var properties = RequireObject(root, "properties", Name);
        if (!properties.TryGetProperty("timeseries", out var series) ||
            series.ValueKind != JsonValueKind.Array ||
            series.GetArrayLength() == 0)
        {
            throw new InvalidOperationException($"{Name}: 'properties.timeseries' is missing or empty.");
        }

        var instant = RequireObject(RequireObject(series[0], "data", Name), "instant", $"{Name}.data");
        return RequireNumber(RequireObject(instant, "details", Name), "air_temperature", $"{Name}.details");
    }

    /// <inheritdoc />
    protected override DateTimeOffset ReadObservedUtc(JsonElement root) =>
        root.TryGetProperty("properties", out var properties) &&
        properties.TryGetProperty("timeseries", out var series) &&
        series.ValueKind == JsonValueKind.Array &&
        series.GetArrayLength() > 0 &&
        series[0].TryGetProperty("time", out var time)
            ? ParseTimestamp(time.GetString())
            : DateTimeOffset.UtcNow;
}
