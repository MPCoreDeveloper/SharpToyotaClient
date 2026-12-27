using SharpToyotaClient.Dashboard.Services;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Web-Mercator projection and OSM tile selection for the trip map.</summary>
public sealed class TileMapTests
{
    // A real bZ4X commute: home in Utrecht to work in Nieuwegein (~14 km).
    private static readonly (double Lat, double Lon)[] Route =
    [
        (52.0907, 5.1214),
        (52.0750, 5.1150),
        (52.0500, 5.1050),
        (52.0300, 5.0900),
    ];

    [Fact]
    public void Returns_null_without_usable_points()
    {
        Assert.Null(TileMap.Create([]));
        Assert.Null(TileMap.Create([(99, 999)]));
        Assert.Null(TileMap.FromJson(null));
    }

    [Fact]
    public void Chooses_a_street_level_zoom_and_covers_the_canvas()
    {
        var map = TileMap.Create(Route, width: 640, height: 260);

        Assert.NotNull(map);
        Assert.InRange(map.Zoom, 10, 18);
        Assert.NotEmpty(map.Tiles);

        // Tiles are the ones for this zoom and come from the documented host.
        Assert.All(map.Tiles, tile =>
        {
            Assert.StartsWith($"https://tile.openstreetmap.org/{map.Zoom}/", tile.Url, StringComparison.Ordinal);
            Assert.EndsWith(".png", tile.Url, StringComparison.Ordinal);
            Assert.Equal(256, tile.Size);
        });

        // The tile grid covers the whole canvas (no grey gap) for a route inside the world bounds.
        Assert.True(map.Tiles.Min(tile => tile.X) <= 0.1);
        Assert.True(map.Tiles.Min(tile => tile.Y) <= 0.1);
        Assert.True(map.Tiles.Max(tile => tile.X + tile.Size) >= map.Width - 0.1);
        Assert.True(map.Tiles.Max(tile => tile.Y + tile.Size) >= map.Height - 0.1);
    }

    [Fact]
    public void Projects_the_track_inside_the_canvas_with_north_up()
    {
        var map = TileMap.Create(Route, width: 640, height: 260);

        Assert.NotNull(map);
        Assert.StartsWith("M", map.Path);
        Assert.Contains("L", map.Path);
        Assert.Equal(4, map.PointCount);

        foreach (var point in new[] { map.Start, map.End })
        {
            Assert.InRange(point.X, 0, 640);
            Assert.InRange(point.Y, 0, 260);
        }

        // The route heads south (Nieuwegein), so the end marker sits lower than the start marker.
        Assert.True(map.End.Y > map.Start.Y);
    }

    [Fact]
    public void Short_trips_get_a_street_level_zoom()
    {
        // 300 m around the corner: the map must zoom in, not show the whole province.
        var map = TileMap.Create([(52.0907, 5.1214), (52.0920, 5.1230)], width: 640, height: 260);

        Assert.NotNull(map);
        Assert.InRange(map.Zoom, 15, 18);
    }

    [Fact]
    public void Distance_matches_the_sum_of_the_segments()
    {
        var map = TileMap.Create(Route);

        var expected = 0d;
        for (var index = 1; index < Route.Length; index++)
        {
            expected += RouteGeometry.DistanceKm(
                Route[index - 1].Lat, Route[index - 1].Lon,
                Route[index].Lat, Route[index].Lon);
        }

        Assert.NotNull(map);
        Assert.Equal(Math.Round(expected, 1), map.DistanceKm, 1);
    }
}
