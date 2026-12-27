using System.Globalization;
using System.Text.Json;
using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Services.Weather;

/// <summary>
/// Reads the current air temperature from the KNMI Data Platform (EDR API), using the near real-time
/// 10-minute in-situ observations from Dutch weather stations.
/// </summary>
/// <remarks>
/// <para>
/// Coverage is the Netherlands. The API needs a free API key from the KNMI Data Platform; it is sent
/// as the raw <c>Authorization</c> header, which is what KNMI's documentation shows. Because a key is
/// required it is stored in the encrypted secret store, exactly like the OpenWeatherMap key.
/// </para>
/// <para>
/// The request asks the EDR <c>position</c> endpoint for <c>ta</c> (air temperature) at the rounded
/// coordinates; the service resolves the nearest station and answers with CoverageJSON.
/// </para>
/// </remarks>
public sealed class KnmiWeatherClient(
    HttpClient httpClient,
    WeatherSettingsProvider settings,
    ILogger<KnmiWeatherClient>? logger = null,
    string? baseUrl = null) : WeatherClientBase(httpClient, logger)
{
    /// <summary>Public KNMI EDR endpoint used when no override is configured.</summary>
    public const string DefaultBaseUrl = "https://api.dataplatform.knmi.nl/edr/v1/collections/10-minute-in-situ-meteorological-observations/position"; // NOSONAR: public API base URL, overridable

    /// <summary>EDR parameter name of the air temperature in degrees Celsius.</summary>
    public const string TemperatureParameter = "ta";

    private readonly string _baseUrl = string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.Trim();

    /// <inheritdoc />
    public override string Name => WeatherProviders.Knmi;

    /// <inheritdoc />
    protected override Uri BuildRequestUri(double latitude, double longitude)
    {
        var separator = _baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';

        // EDR uses WKT POINT(x y), so longitude comes first.
        return new Uri(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{_baseUrl}{separator}coords=POINT({longitude:0.##} {latitude:0.##})&parameter-name={TemperatureParameter}"),
            UriKind.Absolute);
    }

    /// <inheritdoc />
    protected override async ValueTask ConfigureRequestAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var apiKey = await settings.GetApiKeyAsync(WeatherProviders.Knmi, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException(
                "KNMI needs an API key. Request one at https://developer.dataplatform.knmi.nl/edr-api and add it in Settings → Ambient temperature, or pick a keyless provider.");
        }

        // KNMI documents the raw key in the Authorization header (no "Bearer" prefix).
        request.Headers.TryAddWithoutValidation("Authorization", apiKey.Trim());
    }

    /// <inheritdoc />
    protected override double ReadTemperature(JsonElement root)
    {
        var range = RequireObject(RequireObject(root, "ranges", Name), TemperatureParameter, $"{Name}.ranges");
        if (!range.TryGetProperty("values", out var values) ||
            values.ValueKind != JsonValueKind.Array ||
            values.GetArrayLength() == 0)
        {
            throw new InvalidOperationException($"{Name}: 'ranges.{TemperatureParameter}.values' is missing or empty.");
        }

        var first = values[0];
        if (first.ValueKind != JsonValueKind.Number || !first.TryGetDouble(out var temperature))
        {
            throw new InvalidOperationException(
                $"{Name}: no '{TemperatureParameter}' value at this position (null in the response).");
        }

        return temperature;
    }

    /// <inheritdoc />
    protected override DateTimeOffset ReadObservedUtc(JsonElement root)
    {
        if (root.TryGetProperty("domain", out var domain) &&
            domain.TryGetProperty("axes", out var axes) &&
            axes.TryGetProperty("t", out var time) &&
            time.TryGetProperty("values", out var values) &&
            values.ValueKind == JsonValueKind.Array &&
            values.GetArrayLength() > 0 &&
            values[0].ValueKind == JsonValueKind.String)
        {
            return ParseTimestamp(values[0].GetString());
        }

        return DateTimeOffset.UtcNow;
    }

    /// <inheritdoc />
    protected override string DescribeFailure(System.Net.HttpStatusCode status) => status switch
    {
        System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden =>
            $"{status} — the KNMI API key was rejected. Check the key from the KNMI Data Platform in Settings",
        System.Net.HttpStatusCode.NotFound =>
            $"{status} — KNMI has no station near this position; the station network covers the Netherlands",
        _ => base.DescribeFailure(status),
    };
}
