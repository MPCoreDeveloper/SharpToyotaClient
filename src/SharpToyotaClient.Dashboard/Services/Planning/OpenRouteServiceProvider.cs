using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>
/// OpenRouteService as routing engine. Needs a free API key, returns elevation when asked for it, but
/// no per-way speed limits — which is why BRouter is the default.
/// </summary>
public sealed class OpenRouteServiceProvider(
    HttpClient httpClient,
    IOptions<PlanningOptions> options,
    ILogger<OpenRouteServiceProvider>? logger = null) : IRouteProvider
{
    /// <summary>Host used when <see cref="PlanningOptions.BaseUrl"/> is empty.</summary>
    internal const string DefaultBaseUrl = "https://api.openrouteservice.org";

    /// <summary>Maximum number of positions kept in <see cref="RoutePath.Geometry"/>.</summary>
    internal const int MaxGeometryPoints = 500;

    private readonly HttpClient _httpClient = httpClient;
    private readonly PlanningOptions _options = options.Value;

    /// <inheritdoc />
    public string Name => PlanningProviders.OpenRouteService;

    /// <inheritdoc />
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.ApiKey);

    /// <inheritdoc />
    public string Profile => _options.ProfileFor(PlanningProviders.OpenRouteService);

    /// <inheritdoc />
    public async Task<RoutePath> GetRouteAsync(
        IReadOnlyList<GeoPoint> waypoints,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(waypoints);

        if (!IsConfigured)
        {
            throw new RoutingException("OpenRouteService needs an API key (ROUTING_API_KEY).");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, BuildUri())
        {
            Content = new StringContent(BuildBody(waypoints), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(_options.ApiKey);

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new RoutingException(
                $"OpenRouteService returned {(int)response.StatusCode} for profile '{Profile}'.");
        }

        var path = Parse(body);
        logger?.LogDebug(
            "OpenRouteService planned {DistanceKm} km in {Minutes} min",
            path.DistanceKm,
            path.DurationMinutes);
        return path;
    }

    /// <summary>Builds the directions URI; visible to the offline tests.</summary>
    internal Uri BuildUri()
    {
        var baseUrl = string.IsNullOrWhiteSpace(_options.BaseUrl) ? DefaultBaseUrl : _options.BaseUrl.TrimEnd('/');
        return new Uri($"{baseUrl}/v2/directions/{Uri.EscapeDataString(Profile)}/geojson");
    }

    /// <summary>Builds the request body for the given way points; visible to the offline tests.</summary>
    /// <param name="waypoints">Positions to visit, in order.</param>
    internal static string BuildBody(IReadOnlyList<GeoPoint> waypoints)
    {
        ArgumentNullException.ThrowIfNull(waypoints);

        var coordinates = string.Join(
            ",",
            waypoints.Select(point => string.Create(
                CultureInfo.InvariantCulture,
                $"[{point.Longitude:0.#####},{point.Latitude:0.#####}]")));

        return $"{{\"coordinates\":[{coordinates}],\"elevation\":true,\"instructions\":false}}";
    }

    /// <summary>Parses an ORS GeoJSON response; visible to the offline tests.</summary>
    /// <param name="json">Response body.</param>
    internal RoutePath Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (!root.TryGetProperty("features", out var features) ||
            features.ValueKind != JsonValueKind.Array ||
            features.GetArrayLength() == 0)
        {
            throw new RoutingException("OpenRouteService returned no route (empty feature collection).");
        }

        var feature = features[0];
        var properties = feature.GetProperty("properties");
        if (!properties.TryGetProperty("summary", out var summary))
        {
            throw new RoutingException("OpenRouteService returned a route without a summary.");
        }

        var distanceKm = Number(summary, "distance") / 1000d;
        var durationMinutes = Number(summary, "duration") / 60d;
        if (distanceKm <= 0 || durationMinutes <= 0)
        {
            throw new RoutingException("OpenRouteService returned a route without distance or duration.");
        }

        var geometry = ReadGeometry(feature);
        var segments = RouteMath.SegmentsFromGeometry(geometry, distanceKm, durationMinutes);

        return new RoutePath(
            Name,
            Profile,
            Math.Round(distanceKm, 2),
            Math.Round(durationMinutes, 1),
            RouteMath.Downsample(geometry, MaxGeometryPoints),
            segments);
    }

    private static IReadOnlyList<GeoPoint> ReadGeometry(JsonElement feature)
    {
        if (!feature.TryGetProperty("geometry", out var geometry) ||
            !geometry.TryGetProperty("coordinates", out var coordinates) ||
            coordinates.ValueKind != JsonValueKind.Array)
        {
            throw new RoutingException("OpenRouteService returned a route without geometry.");
        }

        var points = new List<GeoPoint>(coordinates.GetArrayLength());
        foreach (var coordinate in coordinates.EnumerateArray())
        {
            if (coordinate.ValueKind != JsonValueKind.Array || coordinate.GetArrayLength() < 2)
            {
                continue;
            }

            var longitude = coordinate[0].GetDouble();
            var latitude = coordinate[1].GetDouble();
            double? elevation = coordinate.GetArrayLength() > 2 && coordinate[2].ValueKind == JsonValueKind.Number
                ? coordinate[2].GetDouble()
                : null;

            points.Add(new GeoPoint(latitude, longitude, elevation));
        }

        if (points.Count < 2)
        {
            throw new RoutingException("OpenRouteService returned a route with fewer than two positions.");
        }

        return points;
    }

    private static double Number(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number)
        {
            throw new RoutingException($"OpenRouteService did not report '{name}'.");
        }

        return value.GetDouble();
    }
}

