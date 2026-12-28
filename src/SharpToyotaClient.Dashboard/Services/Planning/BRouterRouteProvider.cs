using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>
/// BRouter (<c>brouter.de</c> or a self-hosted instance) as routing engine. Keyless, and the only
/// provider that reports per-way speed limits and elevation in the same response.
/// </summary>
/// <remarks>
/// The GeoJSON response carries <c>properties.messages</c>: a header row followed by one row per way
/// with distance, elevation, OSM way tags and cumulative time. Rows are read by column name, so an
/// upstream column change degrades to the geometry fallback instead of silently misreading values.
/// </remarks>
public sealed class BRouterRouteProvider(
    HttpClient httpClient,
    IOptions<PlanningOptions> options,
    ILogger<BRouterRouteProvider>? logger = null) : IRouteProvider
{
    /// <summary>Host used when <see cref="PlanningOptions.BaseUrl"/> is empty.</summary>
    internal const string DefaultBaseUrl = "https://brouter.de";

    /// <summary>Maximum number of positions kept in <see cref="RoutePath.Geometry"/>.</summary>
    internal const int MaxGeometryPoints = 500;

    private readonly HttpClient _httpClient = httpClient;
    private readonly PlanningOptions _options = options.Value;

    /// <inheritdoc />
    public string Name => PlanningProviders.BRouter;

    /// <inheritdoc />
    public bool IsConfigured => true;

    /// <inheritdoc />
    public string Profile => _options.ProfileFor(PlanningProviders.BRouter);

    /// <inheritdoc />
    public async Task<RoutePath> GetRouteAsync(
        IReadOnlyList<GeoPoint> waypoints,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(waypoints);

        using var request = new HttpRequestMessage(HttpMethod.Get, BuildUri(waypoints));
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new RoutingException(
                $"BRouter returned {(int)response.StatusCode} for profile '{Profile}'.");
        }

        var path = Parse(body);
        logger?.LogDebug(
            "BRouter planned {DistanceKm} km in {Minutes} min with {Segments} segments",
            path.DistanceKm,
            path.DurationMinutes,
            path.Segments.Count);
        return path;
    }

    /// <summary>Builds the request URI for the given way points; visible to the offline tests.</summary>
    /// <param name="waypoints">Positions to visit, in order.</param>
    internal Uri BuildUri(IReadOnlyList<GeoPoint> waypoints)
    {
        ArgumentNullException.ThrowIfNull(waypoints);

        var coordinates = string.Join(
            "|",
            waypoints.Select(point => string.Create(
                CultureInfo.InvariantCulture,
                $"{point.Longitude:0.#####},{point.Latitude:0.#####}")));

        var baseUrl = string.IsNullOrWhiteSpace(_options.BaseUrl) ? DefaultBaseUrl : _options.BaseUrl.TrimEnd('/');
        return new Uri(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{baseUrl}/brouter?lonlats={Uri.EscapeDataString(coordinates)}&profile={Uri.EscapeDataString(Profile)}&alternativeidx=0&format=geojson"));
    }

    /// <summary>Parses a BRouter GeoJSON response; visible to the offline tests.</summary>
    /// <param name="json">Response body.</param>
    internal RoutePath Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (!root.TryGetProperty("features", out var features) ||
            features.ValueKind != JsonValueKind.Array ||
            features.GetArrayLength() == 0)
        {
            throw new RoutingException("BRouter returned no route (empty feature collection).");
        }

        var feature = features[0];
        var properties = feature.GetProperty("properties");
        var geometry = ReadGeometry(feature);

        var distanceKm = ReadNumber(properties, "track-length") / 1000d;
        var durationMinutes = ReadNumber(properties, "total-time") / 60d;
        if (distanceKm <= 0 || durationMinutes <= 0)
        {
            throw new RoutingException("BRouter returned a route without distance or duration.");
        }

        var segments = ReadMessages(properties, geometry);
        if (segments.Count == 0)
        {
            segments = RouteMath.SegmentsFromGeometry(geometry, distanceKm, durationMinutes);
        }

        segments = Normalise(segments, distanceKm, durationMinutes);

        return new RoutePath(
            Name,
            Profile,
            Math.Round(distanceKm, 2),
            Math.Round(durationMinutes, 1),
            RouteMath.Downsample(geometry, MaxGeometryPoints),
            segments);
    }

    private static IReadOnlyList<RouteSegment> ReadMessages(JsonElement properties, IReadOnlyList<GeoPoint> geometry)
    {
        if (!properties.TryGetProperty("messages", out var messages) ||
            messages.ValueKind != JsonValueKind.Array ||
            messages.GetArrayLength() < 2)
        {
            return [];
        }

        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        foreach (var name in messages[0].EnumerateArray())
        {
            if (name.ValueKind == JsonValueKind.String && name.GetString() is { } text)
            {
                columns[text] = index;
            }

            index++;
        }

        if (!columns.TryGetValue("Distance", out var distanceColumn) ||
            !columns.TryGetValue("Time", out var timeColumn))
        {
            return [];
        }

        var hasElevation = columns.TryGetValue("Elevation", out var elevationColumn);
        var hasWayTags = columns.TryGetValue("WayTags", out var wayTagsColumn);
        var hasLongitude = columns.TryGetValue("Longitude", out var longitudeColumn);
        var hasLatitude = columns.TryGetValue("Latitude", out var latitudeColumn);

        var rows = new List<(double Km, double Seconds, double? Elevation, string? Tags, GeoPoint? Point)>();
        foreach (var row in messages.EnumerateArray().Skip(1))
        {
            if (row.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var metres = ReadCell(row, distanceColumn);
            if (metres is not > 0)
            {
                continue;
            }

            GeoPoint? point = null;
            if (hasLongitude && hasLatitude &&
                ReadCell(row, longitudeColumn) is { } longitude &&
                ReadCell(row, latitudeColumn) is { } latitude)
            {
                point = new GeoPoint(
                    ScaleLatitude(latitude),
                    ScaleLongitude(longitude),
                    hasElevation ? ReadCell(row, elevationColumn) : null);
            }

            rows.Add((
                metres.Value / 1000d,
                ReadCell(row, timeColumn) ?? 0,
                hasElevation ? ReadCell(row, elevationColumn) : null,
                hasWayTags ? ReadCellText(row, wayTagsColumn) : null,
                point));
        }

        if (rows.Count == 0)
        {
            return [];
        }

        // BRouter reports cumulative seconds; a provider variant that reports per-way seconds must not
        // produce negative durations, so the sign of the deltas decides how the column is read.
        var cumulative = rows.Zip(rows.Skip(1)).All(pair => pair.Second.Seconds >= pair.First.Seconds);

        var segments = new List<RouteSegment>(rows.Count);
        double previousSeconds = 0;
        double? previousElevation = null;
        GeoPoint? previousPoint = null;

        foreach (var row in rows)
        {
            var seconds = cumulative ? Math.Max(0, row.Seconds - previousSeconds) : row.Seconds;
            previousSeconds = cumulative ? row.Seconds : previousSeconds + row.Seconds;

            var climb = 0d;
            var descent = 0d;
            if (row.Elevation is { } elevation)
            {
                if (previousElevation is { } earlier)
                {
                    var delta = elevation - earlier;
                    climb = Math.Max(0, delta);
                    descent = Math.Max(0, -delta);
                }

                previousElevation = elevation;
            }

            var start = previousPoint ?? row.Point ?? geometry[0];
            var end = row.Point ?? start;
            var (limit, roadClass) = ReadWayTags(row.Tags);

            segments.Add(new RouteSegment(
                row.Km,
                seconds / 60d,
                limit,
                roadClass,
                climb,
                descent,
                RouteMath.BearingDegrees(start, end),
                start));

            previousPoint = end;
        }

        return segments;
    }



    private static IReadOnlyList<RouteSegment> Normalise(
        IReadOnlyList<RouteSegment> segments,
        double distanceKm,
        double durationMinutes)
    {
        var totalDistance = segments.Sum(segment => segment.DistanceKm);
        var totalDuration = segments.Sum(segment => segment.DurationMinutes);

        var distanceScale = totalDistance > 0 ? distanceKm / totalDistance : 1d;
        var durationScale = totalDuration > 0 ? durationMinutes / totalDuration : 1d;
        if (Math.Abs(distanceScale - 1) < 0.02 && Math.Abs(durationScale - 1) < 0.02)
        {
            return segments;
        }

        return segments
            .Select(segment => segment with
            {
                DistanceKm = segment.DistanceKm * distanceScale,
                DurationMinutes = Math.Max(0.001, segment.DurationMinutes * durationScale),
            })
            .ToList();
    }

    private static IReadOnlyList<GeoPoint> ReadGeometry(JsonElement feature)
    {
        if (!feature.TryGetProperty("geometry", out var geometry) ||
            !geometry.TryGetProperty("coordinates", out var coordinates) ||
            coordinates.ValueKind != JsonValueKind.Array)
        {
            throw new RoutingException("BRouter returned a route without geometry.");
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
            throw new RoutingException("BRouter returned a route with fewer than two positions.");
        }

        return points;
    }

    private static double ReadNumber(JsonElement properties, string name)
    {
        if (!properties.TryGetProperty(name, out var value))
        {
            throw new RoutingException($"BRouter did not report '{name}'.");
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDouble(out var number) => number,
            JsonValueKind.String when double.TryParse(
                value.GetString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var parsed) => parsed,
            _ => throw new RoutingException($"BRouter reported a non-numeric '{name}'."),
        };
    }

    private static double? ReadCell(JsonElement row, int column)
    {
        if (column < 0 || column >= row.GetArrayLength())
        {
            return null;
        }

        var cell = row[column];
        if (cell.ValueKind == JsonValueKind.Number && cell.TryGetDouble(out var number))
        {
            return number;
        }

        return cell.ValueKind == JsonValueKind.String &&
               double.TryParse(cell.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static string? ReadCellText(JsonElement row, int column)
    {
        if (column < 0 || column >= row.GetArrayLength())
        {
            return null;
        }

        var cell = row[column];
        return cell.ValueKind == JsonValueKind.String ? cell.GetString() : null;
    }

    /// <summary>BRouter scales both coordinates by 1e6 in its message rows (-1363635 ? -1.363635).</summary>
    private static double ScaleLatitude(double value) => Math.Abs(value) > 90 ? value / 1_000_000d : value;

    /// <summary>Companion of <see cref="ScaleLatitude"/> for the longitude column.</summary>
    private static double ScaleLongitude(double value) => Math.Abs(value) > 180 ? value / 1_000_000d : value;

    private static (double? SpeedLimitKmh, string? RoadClass) ReadWayTags(string? tags)
    {
        if (string.IsNullOrWhiteSpace(tags))
        {
            return (null, null);
        }

        double? limit = null;
        string? roadClass = null;

        foreach (var token in tags.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.StartsWith("highway=", StringComparison.Ordinal))
            {
                roadClass = token["highway=".Length..];
            }
            else if (token.StartsWith("maxspeed=", StringComparison.Ordinal))
            {
                var raw = token["maxspeed=".Length..];
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
                    parsed is > 0 and <= 200)
                {
                    limit = parsed;
                }
            }
        }

        return (limit, roadClass);
    }
}

