using System.Globalization;
using System.Text;
using System.Text.Json;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>A position on the SVG canvas used to draw a trip route.</summary>
/// <param name="X">Horizontal position in user units.</param>
/// <param name="Y">Vertical position in user units.</param>
public readonly record struct MapPoint(double X, double Y)
{
    /// <summary>True when both coordinates lie within the projection tolerance.</summary>
    public bool IsNear(double x, double y, double tolerance = 0.05) =>
        Math.Abs(X - x) < tolerance && Math.Abs(Y - y) < tolerance;
}

/// <summary>A trip route projected onto a fixed-size SVG canvas.</summary>
/// <param name="Path">SVG path data (<c>M x,y L x,y …</c>).</param>
/// <param name="Start">Position of the start marker.</param>
/// <param name="End">Position of the end marker.</param>
/// <param name="PointCount">Number of distinct points in the path.</param>
/// <param name="DistanceKm">Great-circle length of the polyline in kilometres.</param>
/// <param name="Width">Canvas width in user units.</param>
/// <param name="Height">Canvas height in user units.</param>
public sealed record RouteShape(
    string Path,
    MapPoint Start,
    MapPoint End,
    int PointCount,
    double DistanceKm,
    double Width,
    double Height);

/// <summary>
/// Turns the route JSON stored on a trip (an array of <c>[lat, lon]</c> pairs) into SVG geometry.
/// </summary>
/// <remarks>
/// The projection is equirectangular with the longitude axis scaled by the cosine of the mean
/// latitude, which is accurate enough for the tens of kilometres a single trip covers. Routes are
/// drawn locally: no tile server, no API key and no coordinates leaving the container.
/// </remarks>
public static class RouteGeometry
{
    /// <summary>Canvas width used by the pages.</summary>
    public const double DefaultWidth = 640;

    /// <summary>Canvas height used by the pages.</summary>
    public const double DefaultHeight = 260;

    private const double DefaultPadding = 16;
    private const double EarthRadiusKm = 6371.0088;

    /// <summary>Parses the stored route JSON into coordinates, skipping malformed entries.</summary>
    public static IReadOnlyList<(double Lat, double Lon)> Parse(string? routeJson)
    {
        if (string.IsNullOrWhiteSpace(routeJson))
        {
            return [];
        }

        double[][]? raw;
        try
        {
            raw = JsonSerializer.Deserialize<double[][]>(routeJson);
        }
        catch (JsonException)
        {
            return [];
        }

        if (raw is null || raw.Length == 0)
        {
            return [];
        }

        var points = new List<(double Lat, double Lon)>(raw.Length);
        foreach (var pair in raw)
        {
            if (pair is { Length: >= 2 } && IsValid(pair[0], pair[1]))
            {
                points.Add((pair[0], pair[1]));
            }
        }

        return points;
    }

    /// <summary>Projects the stored route JSON, or returns <see langword="null"/> when there is nothing to draw.</summary>
    public static RouteShape? FromJson(
        string? routeJson,
        double width = DefaultWidth,
        double height = DefaultHeight) =>
        Project(Parse(routeJson), width, height);

    /// <summary>Projects coordinates onto a canvas, preserving the aspect ratio and adding padding.</summary>
    public static RouteShape? Project(
        IReadOnlyList<(double Lat, double Lon)> points,
        double width = DefaultWidth,
        double height = DefaultHeight,
        double padding = DefaultPadding)
    {
        ArgumentNullException.ThrowIfNull(points);

        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The canvas must have a positive width.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "The canvas must have a positive height.");
        }

        var valid = points.Where(point => IsValid(point.Lat, point.Lon)).ToList();
        if (valid.Count == 0)
        {
            return null;
        }

        var minLat = valid.Min(point => point.Lat);
        var maxLat = valid.Max(point => point.Lat);
        var minLon = valid.Min(point => point.Lon);
        var maxLon = valid.Max(point => point.Lon);

        var cosMeanLatitude = Math.Max(Math.Cos((minLat + maxLat) / 2 * (Math.PI / 180)), 1e-6);
        var spanX = (maxLon - minLon) * cosMeanLatitude;
        var spanY = maxLat - minLat;

        var inset = Math.Max(Math.Min(padding, (Math.Min(width, height) / 2) - 1), 0);
        var usableWidth = Math.Max(width - (2 * inset), 1);
        var usableHeight = Math.Max(height - (2 * inset), 1);

        // A single point (or a route without movement) is drawn in the middle of the canvas.
        var scale = spanX <= 0 && spanY <= 0
            ? 1
            : Math.Min(
                spanX > 0 ? usableWidth / spanX : double.MaxValue,
                spanY > 0 ? usableHeight / spanY : double.MaxValue);

        var offsetX = (width - (spanX * scale)) / 2;
        var offsetY = (height - (spanY * scale)) / 2;

        var path = new StringBuilder(valid.Count * 16);
        var pointCount = 0;
        var distanceKm = 0d;
        var start = default(MapPoint);
        var previous = default(MapPoint);
        var previousLat = 0d;
        var previousLon = 0d;

        foreach (var (lat, lon) in valid)
        {
            var x = Math.Round(offsetX + ((lon - minLon) * cosMeanLatitude * scale), 1);
            var y = Math.Round(offsetY + ((maxLat - lat) * scale), 1);

            if (pointCount > 0 && previous.IsNear(x, y))
            {
                continue;
            }

            if (pointCount > 0)
            {
                distanceKm += DistanceKm(previousLat, previousLon, lat, lon);
            }

            previousLat = lat;
            previousLon = lon;
            previous = new MapPoint(x, y);

            path.Append(pointCount == 0 ? 'M' : 'L')
                .Append(x.ToString("0.#", CultureInfo.InvariantCulture)).Append(',')
                .Append(y.ToString("0.#", CultureInfo.InvariantCulture));

            if (pointCount == 0)
            {
                start = previous;
            }

            pointCount++;
        }

        if (pointCount == 0)
        {
            return null;
        }

        return new RouteShape(
            Path: path.ToString(),
            Start: start,
            End: previous,
            PointCount: pointCount,
            DistanceKm: Math.Round(distanceKm, 1),
            Width: width,
            Height: height);
    }

    /// <summary>Great-circle (haversine) distance between two coordinates in kilometres.</summary>
    public static double DistanceKm(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        var lat1 = latitude1 * (Math.PI / 180);
        var lat2 = latitude2 * (Math.PI / 180);
        var deltaLat = lat2 - lat1;
        var deltaLon = (longitude2 - longitude1) * (Math.PI / 180);

        var a = (Math.Sin(deltaLat / 2) * Math.Sin(deltaLat / 2)) +
                (Math.Cos(lat1) * Math.Cos(lat2) * Math.Sin(deltaLon / 2) * Math.Sin(deltaLon / 2));

        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    private static bool IsValid(double latitude, double longitude) =>
        double.IsFinite(latitude) && double.IsFinite(longitude) &&
        latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180;
}
