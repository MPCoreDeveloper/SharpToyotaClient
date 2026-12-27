using System.Globalization;
using System.Text.Json;

namespace SharpToyotaClient.Dashboard.Services;

/// <summary>
/// Unit conversions and safe parsing for the loosely typed values the MyToyota API returns
/// (<c>RangeValue.value</c> is <see cref="object"/> and shows up as a string, a long or a double).
/// </summary>
public static class Units
{
    private const double MilesToKm = 1.609344;
    private const double MetresToKm = 0.001;

    /// <summary>Parses any numeric representation, or returns <see langword="null"/>.</summary>
    /// <remarks>
    /// <c>RangeValue.value</c> is declared as <see cref="object"/>; System.Text.Json materialises that
    /// as a <see cref="JsonElement"/>, which is why JSON elements are unwrapped here. Without this
    /// branch the bZ4X electric payload (<c>{"evRange":{"value":287.7,"unit":"km"}}</c>) would map to
    /// an empty range.
    /// </remarks>
    public static double? ToDouble(object? value) => value switch
    {
        null => null,
        double d => d,
        float f => f,
        decimal m => (double)m,
        int i => i,
        long l => l,
        short s => s,
        JsonElement { ValueKind: JsonValueKind.Number } element when element.TryGetDouble(out var number) => number,
        JsonElement { ValueKind: JsonValueKind.String } element
            when double.TryParse(element.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedElement) => parsedElement,
        JsonElement { ValueKind: JsonValueKind.True } => 1,
        JsonElement { ValueKind: JsonValueKind.False } => 0,
        string text when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
        string text when double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var parsed) => parsed,
        _ => null,
    };

    /// <summary>Converts a distance value with its unit to kilometres.</summary>
    public static double? ToKilometres(object? value, string? unit)
    {
        var number = ToDouble(value);
        if (number is null)
        {
            return null;
        }

        var normalised = unit?.Trim().ToLowerInvariant();
        return normalised switch
        {
            "mi" or "mile" or "miles" => number * MilesToKm,
            "m" or "meter" or "metre" or "meters" or "metres" => number * MetresToKm,
            "ft" or "feet" => number * 0.0003048,
            _ => number,
        };
    }

    /// <summary>Rounds a nullable value for storage and display.</summary>
    public static double? Round(double? value, int decimals = 1) =>
        value is null ? null : Math.Round(value.Value, decimals, MidpointRounding.AwayFromZero);

    /// <summary>Parses an API timestamp, tolerating missing offsets.</summary>
    public static DateTimeOffset? ParseTimestamp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;
    }

    /// <summary>Human readable duration, e.g. <c>1h 05m</c>.</summary>
    public static string FormatDuration(int minutes) => minutes switch
    {
        < 0 => "—",
        < 60 => $"{minutes} min",
        _ => $"{minutes / 60}h {minutes % 60:00}m",
    };

    /// <summary>Relative age of a timestamp, e.g. <c>3 min ago</c>.</summary>
    public static string FormatAge(DateTimeOffset? moment, DateTimeOffset now)
    {
        if (moment is null)
        {
            return "never";
        }

        var delta = now - moment.Value;
        if (delta < TimeSpan.Zero)
        {
            delta = TimeSpan.Zero;
        }

        if (delta.TotalMinutes < 1)
        {
            return "just now";
        }

        if (delta.TotalMinutes < 60)
        {
            return $"{(int)delta.TotalMinutes} min ago";
        }

        if (delta.TotalHours < 24)
        {
            return $"{(int)delta.TotalHours} h ago";
        }

        return $"{(int)delta.TotalDays} d ago";
    }
}
