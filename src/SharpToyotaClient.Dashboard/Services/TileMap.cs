using System.Globalization;
using System.Text;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>One OpenStreetMap raster tile placed on the map canvas.</summary>
/// <param name="Url">Tile URL (<c>https://tile.openstreetmap.org/{z}/{x}/{y}.png</c>).</param>
/// <param name="X">Left edge in canvas units.</param>
/// <param name="Y">Top edge in canvas units.</param>
/// <param name="Size">Tile size in canvas units (256).</param>
public sealed record MapTile(string Url, double X, double Y, int Size);

/// <summary>A Web-Mercator map view: OSM tiles plus the trip track projected on top.</summary>
/// <param name="Zoom">Tile zoom level.</param>
/// <param name="Width">Canvas width in user units.</param>
/// <param name="Height">Canvas height in user units.</param>
/// <param name="Tiles">Tiles that cover the canvas.</param>
/// <param name="Path">SVG path of the track in canvas units.</param>
/// <param name="Start">Start marker position.</param>
/// <param name="End">End marker position.</param>
/// <param name="PointCount">Number of distinct track points.</param>
/// <param name="DistanceKm">Length of the track in kilometres.</param>
public sealed record MapView(
    int Zoom,
    double Width,
    double Height,
    IReadOnlyList<MapTile> Tiles,
    string Path,
    MapPoint Start,
    MapPoint End,
    int PointCount,
    double DistanceKm);

/// <summary>
/// Builds a slippy-map view (OSM raster tiles + projected track) for a trip.
/// </summary>
/// <remarks>
/// Tiles are requested by the browser from <c>tile.openstreetmap.org</c>, so the trip's bounding box
/// reaches OpenStreetMap when a route is opened. That is the only network request the dashboard makes
/// outside Toyota and MQTT; <c>MAP_TILES=false</c> turns it off and the page falls back to the
/// tile-less SVG track. Attribution is mandatory ("© OpenStreetMap contributors").
/// </remarks>
public static class TileMap
{
    /// <summary>Canvas width used by the pages.</summary>
    public const double DefaultWidth = 640;

    /// <summary>Canvas height used by the pages.</summary>
    public const double DefaultHeight = 260;

    /// <summary>Standard Web-Mercator tile size.</summary>
    public const int TileSize = 256;

    /// <summary>Tile host; also whitelisted in the CSP <c>img-src</c> directive.</summary>
    public const string TileHost = "https://tile.openstreetmap.org";

    private const int MaxZoom = 18;
    private const int MinZoom = 2;

    /// <summary>Builds the map for stored route JSON, or <see langword="null"/> when there is nothing to draw.</summary>
    public static MapView? FromJson(
        string? routeJson,
        double width = DefaultWidth,
        double height = DefaultHeight) =>
        Create(RouteGeometry.Parse(routeJson), width, height);

    /// <summary>Builds the map for a list of coordinates.</summary>
    public static MapView? Create(
        IReadOnlyList<(double Lat, double Lon)> points,
        double width = DefaultWidth,
        double height = DefaultHeight)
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

        var valid = points
            .Where(point => double.IsFinite(point.Lat) && double.IsFinite(point.Lon) &&
                            point.Lat is >= -85 and <= 85 && point.Lon is >= -180 and <= 180)
            .ToList();

        if (valid.Count == 0)
        {
            return null;
        }

        var minLat = valid.Min(point => point.Lat);
        var maxLat = valid.Max(point => point.Lat);
        var minLon = valid.Min(point => point.Lon);
        var maxLon = valid.Max(point => point.Lon);

        var zoom = ChooseZoom(minLat, maxLat, minLon, maxLon, width, height);
        var worldSize = TileSize * Math.Pow(2, zoom);

        var left = LongitudeToX(minLon, worldSize);
        var right = LongitudeToX(maxLon, worldSize);
        var top = LatitudeToY(maxLat, worldSize);
        var bottom = LatitudeToY(minLat, worldSize);

        var originX = Clamp(((left + right) / 2) - (width / 2), 0, Math.Max(0, worldSize - width));
        var originY = Clamp(((top + bottom) / 2) - (height / 2), 0, Math.Max(0, worldSize - height));

        var tiles = new List<MapTile>();
        var lastTileIndex = (int)Math.Pow(2, zoom) - 1;
        var firstX = Math.Max(0, (int)Math.Floor(originX / TileSize));
        var lastX = Math.Min(lastTileIndex, (int)Math.Floor((originX + width - 1) / TileSize));
        var firstY = Math.Max(0, (int)Math.Floor(originY / TileSize));
        var lastY = Math.Min(lastTileIndex, (int)Math.Floor((originY + height - 1) / TileSize));

        for (var tileY = firstY; tileY <= lastY; tileY++)
        {
            for (var tileX = firstX; tileX <= lastX; tileX++)
            {
                tiles.Add(new MapTile(
                    Url: string.Create(CultureInfo.InvariantCulture, $"{TileHost}/{zoom}/{tileX}/{tileY}.png"),
                    X: Math.Round((tileX * TileSize) - originX, 1),
                    Y: Math.Round((tileY * TileSize) - originY, 1),
                    Size: TileSize));
            }
        }

        var shape = RouteGeometry.Project(valid, width, height, padding: 18);
        var track = ProjectTrack(valid, worldSize, originX, originY);
        if (track.Points.Count == 0)
        {
            return null;
        }

        return new MapView(
            Zoom: zoom,
            Width: width,
            Height: height,
            Tiles: tiles,
            Path: track.Data,
            Start: track.Points[0],
            End: track.Points[^1],
            PointCount: track.Points.Count,
            DistanceKm: shape?.DistanceKm ?? SumDistance(valid));
    }

    private static int ChooseZoom(double minLat, double maxLat, double minLon, double maxLon, double width, double height)
    {
        for (var zoom = MaxZoom; zoom >= MinZoom; zoom--)
        {
            var worldSize = TileSize * Math.Pow(2, zoom);
            var spanX = LongitudeToX(maxLon, worldSize) - LongitudeToX(minLon, worldSize);
            var spanY = LatitudeToY(minLat, worldSize) - LatitudeToY(maxLat, worldSize);

            if (spanX <= width * 0.9 && spanY <= height * 0.9)
            {
                return zoom;
            }
        }

        return MinZoom;
    }

    private static (string Data, List<MapPoint> Points) ProjectTrack(
        IReadOnlyList<(double Lat, double Lon)> points,
        double worldSize,
        double originX,
        double originY)
    {
        var builder = new StringBuilder(points.Count * 16);
        var projected = new List<MapPoint>(points.Count);
        var lastX = double.NaN;
        var lastY = double.NaN;

        foreach (var (lat, lon) in points)
        {
            var x = Math.Round(LongitudeToX(lon, worldSize) - originX, 1);
            var y = Math.Round(LatitudeToY(lat, worldSize) - originY, 1);

            if (projected.Count > 0 && x == lastX && y == lastY)
            {
                continue;
            }

            lastX = x;
            lastY = y;
            projected.Add(new MapPoint(x, y));

            builder.Append(projected.Count == 1 ? 'M' : 'L')
                .Append(x.ToString("0.#", CultureInfo.InvariantCulture)).Append(',')
                .Append(y.ToString("0.#", CultureInfo.InvariantCulture));
        }

        return (builder.ToString(), projected);
    }

    private static double SumDistance(IReadOnlyList<(double Lat, double Lon)> points)
    {
        var total = 0d;
        for (var index = 1; index < points.Count; index++)
        {
            total += RouteGeometry.DistanceKm(
                points[index - 1].Lat, points[index - 1].Lon,
                points[index].Lat, points[index].Lon);
        }

        return Math.Round(total, 1);
    }

    private static double LongitudeToX(double longitude, double worldSize) =>
        (longitude + 180d) / 360d * worldSize;

    private static double LatitudeToY(double latitude, double worldSize)
    {
        var radians = Math.Clamp(latitude, -85, 85) * (Math.PI / 180);
        var mercator = Math.Log(Math.Tan(radians) + (1 / Math.Cos(radians)));
        return (1 - (mercator / Math.PI)) / 2 * worldSize;
    }

    private static double Clamp(double value, double min, double max) =>
        value < min ? min : value > max ? max : value;
}
