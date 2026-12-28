using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>
/// Charging stations from OpenStreetMap through Overpass: keyless, good coverage in the Netherlands
/// and Germany, and the tags carry connectors and power.
/// </summary>
/// <remarks>
/// The query is a bounding box around the route plus the corridor, limited to
/// <c>amenity=charging_station</c>. Ways are asked for with <c>out center</c>, so a station mapped as
/// an area still yields one position.
/// </remarks>
public sealed class OverpassChargePointSource(
    HttpClient httpClient,
    IOptions<PlanningOptions> options,
    ILogger<OverpassChargePointSource>? logger = null) : IChargePointSource
{
    private readonly HttpClient _httpClient = httpClient;
    private readonly PlanningOptions _options = options.Value;

    /// <inheritdoc />
    public string Name => "osm";

    /// <inheritdoc />
    public bool IsConfigured => _options.UseOsmChargers;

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

        var query = BuildQuery(path, corridorKm);
        using var content = new StringContent($"data={Uri.EscapeDataString(query)}", Encoding.UTF8, "application/x-www-form-urlencoded");
        using var response = await _httpClient
            .PostAsync(_options.OverpassUrl, content, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"Overpass returned {(int)response.StatusCode}.",
                inner: null,
                statusCode: response.StatusCode);
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var stations = Parse(body);
        logger?.LogDebug("Overpass returned {Count} charging stations near the route", stations.Count);
        return stations;
    }

    /// <summary>Builds the Overpass QL query for a route and corridor; visible to the tests.</summary>
    /// <param name="path">Route to search around.</param>
    /// <param name="corridorKm">Lateral padding in km.</param>
    internal string BuildQuery(RoutePath path, double corridorKm)
    {
        ArgumentNullException.ThrowIfNull(path);

        var south = path.Geometry.Min(point => point.Latitude);
        var north = path.Geometry.Max(point => point.Latitude);
        var west = path.Geometry.Min(point => point.Longitude);
        var east = path.Geometry.Max(point => point.Longitude);
        var middle = (south + north) / 2;
        var latitudePadding = Math.Max(corridorKm, 0.5) / 111d;
        var longitudePadding = latitudePadding / Math.Max(Math.Cos(middle * Math.PI / 180d), 0.15);

        var box = string.Create(
            CultureInfo.InvariantCulture,
            $"{south - latitudePadding:0.#####},{west - longitudePadding:0.#####}," +
            $"{north + latitudePadding:0.#####},{east + longitudePadding:0.#####}");

        return "[out:json][timeout:25];" +
               $"(" +
               $"node[\"amenity\"=\"charging_station\"]({box});" +
               $"way[\"amenity\"=\"charging_station\"]({box});" +
               $");" +
               "out center tags;";
    }

    /// <summary>Parses an Overpass response; visible to the tests.</summary>
    /// <param name="json">Response body.</param>
    internal static IReadOnlyList<ChargePoint> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("elements", out var elements) ||
            elements.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var stations = new List<ChargePoint>(elements.GetArrayLength());
        foreach (var element in elements.EnumerateArray())
        {
            var latitude = ReadCoordinate(element, "lat", "center", "lat");
            var longitude = ReadCoordinate(element, "lon", "center", "lon");
            if (latitude is null || longitude is null)
            {
                continue;
            }

            var tags = element.TryGetProperty("tags", out var tagElement) && tagElement.ValueKind == JsonValueKind.Object
                ? tagElement
                : default;

            var hasCcs = HasTag(tags, "socket:ccs");
            var hasChademo = HasTag(tags, "socket:chademo");
            var hasType2 = HasTag(tags, "socket:type2");
            var isDc = hasCcs || hasChademo;

            var power = MaxPower(tags);
            if (power is null)
            {
                power = isDc ? 50 : 11;
            }

            var connectors = new List<string>(3);
            if (hasCcs)
            {
                connectors.Add("ccs");
            }

            if (hasChademo)
            {
                connectors.Add("chademo");
            }

            if (hasType2)
            {
                connectors.Add("type2");
            }

            if (!element.TryGetProperty("id", out var idElement) || idElement.ValueKind != JsonValueKind.Number)
            {
                continue;
            }

            var id = string.Create(
                CultureInfo.InvariantCulture,
                $"{ReadText(element, "type") ?? "node"}/{idElement.GetInt64()}");

            stations.Add(new ChargePoint(
                id,
                ReadText(tags, "name") ?? ReadText(tags, "operator") ?? "Charging station",
                latitude.Value,
                longitude.Value,
                Math.Round(power.Value, 1),
                isDc,
                connectors.Count == 0 ? null : string.Join('+', connectors),
                "osm"));
        }

        return stations;
    }

    private static double? ReadCoordinate(JsonElement element, string name, string parent, string nestedName)
    {
        if (element.TryGetProperty(name, out var direct) && direct.ValueKind == JsonValueKind.Number)
        {
            return direct.GetDouble();
        }

        if (element.TryGetProperty(parent, out var container) &&
            container.ValueKind == JsonValueKind.Object &&
            container.TryGetProperty(nestedName, out var nested) &&
            nested.ValueKind == JsonValueKind.Number)
        {
            return nested.GetDouble();
        }

        return null;
    }

    private static string? ReadText(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool HasTag(JsonElement tags, string name) =>
        tags.ValueKind == JsonValueKind.Object &&
        tags.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String &&
        !string.Equals(value.GetString(), "no", StringComparison.OrdinalIgnoreCase);

    private static double? MaxPower(JsonElement tags)
    {
        double? best = null;
        foreach (var key in (string[])["maxpower", "charging_station:output", "socket:ccs:output", "socket:chademo:output", "socket:type2:output"])
        {
            if (ParsePower(ReadText(tags, key)) is { } power && (best is null || power > best))
            {
                best = power;
            }
        }

        return best;
    }

    /// <summary>Reads a power tag such as <c>150 kW</c>, <c>22</c> or <c>50kW</c>.</summary>
    /// <param name="value">Raw tag value.</param>
    internal static double? ParsePower(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var digits = new string(value.Where(c => char.IsAsciiDigit(c) || c == '.').ToArray());
        return double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var power) &&
               power is > 0 and <= 1000
            ? power
            : null;
    }
}

