using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services.Weather;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>
/// Provider parsing and coordinate handling for the automatic ambient-temperature probe. Pure
/// functions only: no HTTP, no database.
/// </summary>
public sealed class WeatherProbeTests
{
    [Theory]
    [InlineData("open-meteo", WeatherProviders.OpenMeteo)]
    [InlineData("Open-Meteo", WeatherProviders.OpenMeteo)]
    [InlineData("open_meteo", WeatherProviders.OpenMeteo)]
    [InlineData(" OpenMeteo ", WeatherProviders.OpenMeteo)]
    [InlineData("brightsky", WeatherProviders.BrightSky)]
    [InlineData("Bright_Sky", WeatherProviders.BrightSky)]
    [InlineData("met-no", WeatherProviders.MetNo)]
    [InlineData("metno", WeatherProviders.MetNo)]
    [InlineData("MET.NO", WeatherProviders.MetNo)]
    [InlineData("openweathermap", WeatherProviders.OpenWeatherMap)]
    [InlineData("OWM", WeatherProviders.OpenWeatherMap)]
    [InlineData("off", null)]
    [InlineData("none", null)]
    [InlineData("disabled", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("metoffice", null)]
    public void Normalize_ReturnsTheCanonicalKeyOrNull(string? configured, string? expected)
    {
        Assert.Equal(expected, WeatherProviders.Normalize(configured));
    }

    [Theory]
    [InlineData("open-meteo", true)]
    [InlineData("brightsky", true)]
    [InlineData("met-no", true)]
    [InlineData("openweathermap", true)]
    [InlineData("off", true)]
    [InlineData("", true)]
    [InlineData(null, true)]
    [InlineData("metoffice", false)]
    [InlineData("openmeteo.be", false)]
    public void IsKnown_FlagsTyposSoTheProbeCanWarn(string? configured, bool expected)
    {
        Assert.Equal(expected, WeatherProviders.IsKnown(configured));
    }

    [Theory]
    [InlineData(52.09, 5.12, true)]
    [InlineData(-33.87, 151.21, true)]
    [InlineData(-90.0, -180.0, true)]
    [InlineData(91.0, 5.0, false)]
    [InlineData(-91.0, 5.0, false)]
    [InlineData(52.0, 181.0, false)]
    [InlineData(52.0, -181.0, false)]
    [InlineData(0.0, 0.0, false)]      // Null Island: "no GPS fix", not a position
    [InlineData(null, 5.0, false)]
    [InlineData(52.0, null, false)]
    public void IsPlausible_RejectsOutOfRangeAndNullIsland(double? latitude, double? longitude, bool expected)
    {
        Assert.Equal(expected, WeatherProbe.IsPlausible(latitude, longitude));
    }

    [Fact]
    public void ResolveCoordinates_PrefersTheConfiguredFixedPosition()
    {
        var snapshot = Snapshot(52.09, 5.12);

        var coordinates = WeatherProbe.ResolveCoordinates(51.5, 4.9, snapshot);

        Assert.NotNull(coordinates);
        Assert.Equal(51.5, coordinates!.Value.Latitude, 3);
        Assert.Equal(4.9, coordinates.Value.Longitude, 3);
    }

    [Fact]
    public void ResolveCoordinates_FallsBackToTheLastVehiclePosition()
    {
        var snapshot = Snapshot(52.09, 5.12);

        var coordinates = WeatherProbe.ResolveCoordinates(null, null, snapshot);

        Assert.NotNull(coordinates);
        Assert.Equal(52.09, coordinates!.Value.Latitude, 3);
        Assert.Equal(5.12, coordinates.Value.Longitude, 3);
    }

    [Fact]
    public void ResolveCoordinates_IgnoresAnInvalidFixedPosition()
    {
        var snapshot = Snapshot(52.09, 5.12);

        var coordinates = WeatherProbe.ResolveCoordinates(999, 999, snapshot);

        Assert.NotNull(coordinates);
        Assert.Equal(52.09, coordinates!.Value.Latitude, 3);
    }

    [Fact]
    public void ResolveCoordinates_ReturnsNullWithoutAnyUsablePosition()
    {
        Assert.Null(WeatherProbe.ResolveCoordinates(null, null, snapshot: null));
        Assert.Null(WeatherProbe.ResolveCoordinates(null, null, Snapshot(0, 0)));
        Assert.Null(WeatherProbe.ResolveCoordinates(null, null, Snapshot(null, null)));
    }

    private static SnapshotRecord Snapshot(double? latitude, double? longitude) => new()
    {
        Id = "VIN1:2026-12-27T21:00:00Z",
        Vin = "VIN1",
        CapturedUtc = new DateTimeOffset(2026, 12, 27, 21, 0, 0, TimeSpan.Zero),
        StoredUtc = new DateTimeOffset(2026, 12, 27, 21, 0, 5, TimeSpan.Zero),
        Source = "sync",
        Latitude = latitude,
        Longitude = longitude,
    };
}
