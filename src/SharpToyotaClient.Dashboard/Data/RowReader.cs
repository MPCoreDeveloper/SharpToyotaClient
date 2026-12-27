using System.Globalization;

namespace SharpToyotaClient.Dashboard.Data;

/// <summary>
/// Helpers for reading <see cref="Dictionary{TKey,TValue}"/> rows returned by SharpCoreDB.
/// SharpCoreDB materialises SQL <c>NULL</c> as <see cref="DBNull"/>, and numeric columns come back as
/// <see cref="int"/>, <see cref="long"/> or <see cref="double"/> depending on the expression, so all
/// reads go through these conversions.
/// </summary>
public static class RowReader
{
    /// <summary>Returns the raw value of <paramref name="column"/> or <see langword="null"/>.</summary>
    public static object? Raw(this IReadOnlyDictionary<string, object> row, string column)
    {
        if (row.TryGetValue(column, out var exact))
        {
            return exact is DBNull ? null : exact;
        }

        foreach (var pair in row)
        {
            if (string.Equals(pair.Key, column, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value is DBNull ? null : pair.Value;
            }
        }

        return null;
    }

    /// <summary>Reads a string column.</summary>
    public static string? AsString(this IReadOnlyDictionary<string, object> row, string column) =>
        row.Raw(column) switch
        {
            null => null,
            string text => text,
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            var other => other.ToString(),
        };

    /// <summary>Reads an integer column.</summary>
    public static int? AsInt(this IReadOnlyDictionary<string, object> row, string column) =>
        row.Raw(column) switch
        {
            null => null,
            int value => value,
            long value => checked((int)value),
            short value => value,
            byte value => value,
            decimal value => (int)value,
            double value => (int)value,
            string text when int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            string text when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedDouble) => (int)parsedDouble,
            bool value => value ? 1 : 0,
            _ => null,
        };

    /// <summary>Reads a floating point column.</summary>
    public static double? AsDouble(this IReadOnlyDictionary<string, object> row, string column) =>
        row.Raw(column) switch
        {
            null => null,
            double value => value,
            float value => value,
            decimal value => (double)value,
            int value => value,
            long value => value,
            string text when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null,
        };

    /// <summary>Reads a boolean column stored as 0/1 or as text.</summary>
    public static bool? AsBool(this IReadOnlyDictionary<string, object> row, string column) =>
        row.Raw(column) switch
        {
            null => null,
            bool value => value,
            int value => value != 0,
            long value => value != 0,
            double value => value != 0,
            string text when bool.TryParse(text, out var parsed) => parsed,
            string text when int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedInt) => parsedInt != 0,
            _ => null,
        };

    /// <summary>Reads an ISO-8601 UTC column.</summary>
    public static DateTimeOffset? AsDate(this IReadOnlyDictionary<string, object> row, string column)
    {
        var text = row.AsString(column);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;
    }

    /// <summary>Formats a timestamp for storage (ISO-8601 UTC, lexicographically sortable).</summary>
    public static string ToDb(this DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    /// <summary>Formats a nullable timestamp for storage.</summary>
    public static object ToDb(this DateTimeOffset? value) =>
        value is null ? DBNull.Value : value.Value.ToDb();

    /// <summary>Formats a nullable value; <see langword="null"/> becomes <see cref="DBNull"/>.</summary>
    public static object OrDbNull<T>(this T? value) where T : struct =>
        value.HasValue ? value.Value : DBNull.Value;

    /// <summary>Formats a nullable string; blank values become <see cref="DBNull"/>.</summary>
    public static object OrDbNull(this string? value) =>
        string.IsNullOrWhiteSpace(value) ? DBNull.Value : value;
}
