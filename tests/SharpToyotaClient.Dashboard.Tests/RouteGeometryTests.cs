using SharpToyotaClient.Dashboard.Services;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Parsing and SVG projection of stored trip routes.</summary>
public sealed class RouteGeometryTests
{
    [Theory]
    [InlineData(10.0, 20.0, 10.04, 20.04, true)]
    [InlineData(10.0, 20.0, 10.06, 20.0, false)]
    [InlineData(10.0, 20.0, 10.0, 20.06, false)]
    public void MapPoint_IsNear_uses_the_projection_tolerance(
        double x,
        double y,
        double otherX,
        double otherY,
        bool expected)
    {
        var point = new MapPoint(x, y);

        Assert.Equal(expected, point.IsNear(otherX, otherY));
    }

    [Fact]
    public void Parse_returns_empty_for_missing_or_malformed_json()
    {
        Assert.Empty(RouteGeometry.Parse(null));
        Assert.Empty(RouteGeometry.Parse(string.Empty));
        Assert.Empty(RouteGeometry.Parse("not json"));
        Assert.Empty(RouteGeometry.Parse("[]"));
    }

    [Fact]
    public void Parse_skips_invalid_entries()
    {
        var points = RouteGeometry.Parse("[[52.09,5.12],[999,5],[52.15],[52.15,5.05]]");

        Assert.Equal(2, points.Count);
        Assert.Equal(52.09, points[0].Lat, 2);
        Assert.Equal(5.05, points[1].Lon, 2);
    }

    [Fact]
    public void FromJson_returns_null_without_points()
    {
        Assert.Null(RouteGeometry.FromJson(null));
        Assert.Null(RouteGeometry.FromJson("[[999,999]]"));
    }

    [Fact]
    public void Projected_points_stay_inside_the_canvas()
    {
        var shape = RouteGeometry.FromJson(
            "[[52.0900,5.1200],[52.1500,5.0500],[52.2200,4.9500]]",
            width: 640,
            height: 260);

        Assert.NotNull(shape);
        Assert.Equal(640, shape.Width);
        Assert.Equal(260, shape.Height);
        Assert.Equal(3, shape.PointCount);
        Assert.StartsWith("M", shape.Path);
        Assert.Contains("L", shape.Path);

        foreach (var point in new[] { shape.Start, shape.End })
        {
            Assert.InRange(point.X, 0, 640);
            Assert.InRange(point.Y, 0, 260);
        }
    }

    [Fact]
    public void A_single_point_is_centered()
    {
        var shape = RouteGeometry.Project([(52.09, 5.12)], width: 100, height: 50, padding: 10);

        Assert.NotNull(shape);
        Assert.Equal(50, shape.Start.X, 1);
        Assert.Equal(25, shape.Start.Y, 1);
        Assert.Equal(0, shape.DistanceKm, 1);
    }

    [Fact]
    public void Route_distance_adds_up_the_segments()
    {
        var points = new (double Lat, double Lon)[] { (52.09, 5.12), (52.15, 5.05), (52.22, 4.95) };

        var shape = RouteGeometry.Project(points);

        Assert.NotNull(shape);
        var expected =
            RouteGeometry.DistanceKm(points[0].Lat, points[0].Lon, points[1].Lat, points[1].Lon) +
            RouteGeometry.DistanceKm(points[1].Lat, points[1].Lon, points[2].Lat, points[2].Lon);

        Assert.Equal(expected, shape.DistanceKm, 1);
    }

    [Fact]
    public void Distance_uses_the_great_circle()
    {
        // One degree of latitude is roughly 111.2 km anywhere on the globe.
        Assert.InRange(RouteGeometry.DistanceKm(0, 0, 1, 0), 111.1, 111.3);
        Assert.Equal(0, RouteGeometry.DistanceKm(52.09, 5.12, 52.09, 5.12), 6);
    }

    [Fact]
    public void A_flat_route_does_not_divide_by_zero()
    {
        var shape = RouteGeometry.Project([(52.09, 5.10), (52.09, 5.20)], width: 320, height: 120);

        Assert.NotNull(shape);
        Assert.Equal(2, shape.PointCount);
        Assert.InRange(shape.Start.Y, 0, 120);
        Assert.InRange(shape.End.Y, 0, 120);
    }
}
