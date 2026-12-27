using System.Text.Json;
using SharpToyotaClient.Dashboard.Services;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Numeric parsing of the loosely typed MyToyota values (string, number, JSON element).</summary>
public sealed class UnitsTests
{
    [Fact]
    public void Reads_json_element_numbers_and_strings()
    {
        using var document = JsonDocument.Parse("""{"evRange":287.7,"odometer":30975,"text":"41.5","flag":true}""");
        var root = document.RootElement;

        Assert.Equal(287.7, Units.ToDouble(root.GetProperty("evRange"))!.Value, 1);
        Assert.Equal(30975d, Units.ToDouble(root.GetProperty("odometer"))!.Value, 1);
        Assert.Equal(41.5, Units.ToDouble(root.GetProperty("text"))!.Value, 1);
        Assert.Equal(1d, Units.ToDouble(root.GetProperty("flag"))!.Value, 1);
        Assert.Null(Units.ToDouble(JsonDocument.Parse("null").RootElement));
    }

    [Fact]
    public void Converts_json_element_ranges_with_their_unit()
    {
        using var document = JsonDocument.Parse("""{"value":287.7,"unit":"km"}""");
        var range = document.RootElement;

        Assert.Equal(287.7, Units.ToKilometres(range.GetProperty("value"), range.GetProperty("unit").GetString())!.Value, 1);
        Assert.Equal(463.0, Units.ToKilometres(range.GetProperty("value"), "mi")!.Value, 1);
    }
}
