using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>
/// Charging stations from Open Charge Map: worldwide, needs a free API key, and its connectors and
/// power values are more structured than OSM tags.
/// </summary>
public sealed class OpenChargeMapSource(
    HttpClient httpClient,
    IOptions<PlanningOptions> options,
    ILogger<OpenChargeMapSource>? logger = null) : IChargePointSource
{
    private readonly HttpClient _httpClient = httpClient;
    private readonly PlanningOptions _options = options.Value;

    /// <inheritdoc />
    public string Name => "ocm";

    /// <inheritdoc />
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.OpenChargeMapKey);

    /// <inheritdoc />
    public async Task<IReadOnlyList<ChargePoint>> FindAlongAsync(
        RoutePath path,
        double corridorKm,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!IsConfigured || path.Geometry.Count < 2)
        {
            return [];
        }

        using var response = await _httpClient
            .GetAsync(BuildUri(path, corridorKm), cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"Open Charge Map returned {(int)response.StatusCode}.",
                inner: null,
                statusCode: response.StatusCode);
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var stations = Parse(body);
        logger?.LogDebug("Open Charge Map returned {Count} charging stations near the route", stations.Count);
        return stations;
    }

    /// <summary>Builds the POI query for a route and corridor; visible to the tests.</summary>
    /// <param name="path">Route to search around.</param>
    /// <param name="corridorKm">Lateral padding in km.</param>
    internal Uri BuildUri(RoutePath path, double corridorKm)
    {
        ArgumentNullException.ThrowIfNull(path);

        var south = path.Geometry.Min(point => point.Latitude);
        var north = path.Geometry.Max(point => point.Latitude);
        var west = path.Geometry.Min(point => point.Longitude);
        var east = path.Geometry.Max(point => point.Longitude);
        var middle = (south + north) / 2;
        var latitudePadding = Math.Max(corridorKm, 0.5) / 111d;
        var longitudePadding = latitudePadding / Math.Max(Math.Cos(middle * Math.PI / 180d), 0.15);

        var box = string.Format(
            CultureInfo.InvariantCulture,
            "({0:0.#####},{1:0.#####},{2:0.#####},{3:0.#####})",
            south - latitudePadding,
            west - longitudePadding,
            north + latitudePadding,
            east + longitudePadding);

        var baseUrl = string.IsNullOrWhiteSpace(_options.OpenChargeMapUrl)
            ? "https://api.openchargemap.io"
            : _options.OpenChargeMapUrl.TrimEnd('/');

        return new Uri(
            $"{baseUrl}/v3/poi/?output=json&compact=true&verbose=false&maxresults=1000" +
            $"&boundingbox={Uri.EscapeDataString(box)}&key={Uri.EscapeDataString(_options.OpenChargeMapKey)}");
    }

    /// <summary>Parses an Open Charge Map response; visible to the tests.</summary>
    /// <param name="json">Response body.</param>
    internal static IReadOnlyList<ChargePoint> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var stations = new List<ChargePoint>(document.RootElement.GetArrayLength());
        foreach (var poi in document.RootElement.EnumerateArray())
        {
            if (!poi.TryGetProperty("AddressInfo", out var address) || address.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (!TryNumber(address, "Latitude", out var latitude) ||
                !TryNumber(address, "Longitude", out var longitude))
            {
                continue;
            }

            var (isDc, power, connectors) = ReadConnections(poi);
            var id = poi.TryGetProperty("ID", out var idValue) && idValue.ValueKind == JsonValueKind.Number
                ? idValue.GetInt64().ToString(CultureInfo.InvariantCulture)
                : string.Create(CultureInfo.InvariantCulture, $"{latitude:0.#####},{longitude:0.#####}");

            stations.Add(new ChargePoint(
                $"ocm/{id}",
                ReadText(address, "Title") ?? "Charging station",
                latitude,
                longitude,
                power,
                isDc,
                connectors,
                "ocm"));
        }

        return stations;
    }

    private static (bool IsDc, double PowerKw, string? Connectors) ReadConnections(JsonElement poi)
    {
        if (!poi.TryGetProperty("Connections", out var connections) || connections.ValueKind != JsonValueKind.Array)
        {
            return (false, 11, null);
        }

        var isDc = false;
        var dcPower = 0d;
        var acPower = 0d;
        var connectors = new List<string>(3);

        foreach (var connection in connections.EnumerateArray())
        {
            var title = connection.TryGetProperty("ConnectionType", out var type) && type.ValueKind == JsonValueKind.Object
                ? ReadText(type, "Title")
                : null;

            if (!string.IsNullOrWhiteSpace(title))
            {
                connectors.Add(title);
            }

            var power = TryNumber(connection, "PowerKW", out var value) ? value : 0;
            var directCurrent = title is not null &&
                                (title.Contains("CCS", StringComparison.OrdinalIgnoreCase) ||
                                 title.Contains("CHAdeMO", StringComparison.OrdinalIgnoreCase) ||
                                 title.Contains("Tesla", StringComparison.OrdinalIgnoreCase));

            if (directCurrent)
            {
                isDc = true;
                dcPower = Math.Max(dcPower, power);
            }
            else
            {
                acPower = Math.Max(acPower, power);
            }
        }

        var taken = isDc ? Math.Max(dcPower, 50) : Math.Max(acPower, 11);
        var summary = connectors.Count == 0 ? null : string.Join('+', connectors.Distinct(StringComparer.OrdinalIgnoreCase));

        return (isDc, Math.Round(taken, 1), summary);
    }

    private static bool TryNumber(JsonElement parent, string name, out double value)
    {
        value = 0;
        return parent.TryGetProperty(name, out var element) &&
               element.ValueKind == JsonValueKind.Number &&
               element.TryGetDouble(out value);
    }

    private static string? ReadText(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}

