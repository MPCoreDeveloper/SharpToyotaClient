using System.Globalization;

namespace SharpToyotaClient.Dashboard.Data;

/// <summary>
/// Renders CLR values as SQL literals so a repository can hand many statements to
/// <c>IDatabase.ExecuteBatchSQL</c> — the batched write path SharpCoreDB offers for single-file storage.
/// </summary>
/// <remarks>
/// The batch API takes statement text only (there is no parameter dictionary), so the values have to be
/// rendered. That is only safe when the escaping is exact: measured on SharpCoreDB 2.3.21, its default
/// (Native) dialect parses leniently and an unterminated literal is **not** refused — it is stored. An
/// escaping bug would therefore write wrong data instead of failing, which is why every branch here is
/// pinned by <c>SqlLiteralTests</c> and why repositories that use it are covered by round-trip tests.
/// </remarks>
public static class SqlLiteral
{
    /// <summary>Renders one value: <c>NULL</c>, a number, or a single-quoted, escaped string.</summary>
    /// <param name="value">The value to render.</param>
    /// <returns>SQL text for that value.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A floating-point value is NaN or infinite.</exception>
    public static string Format(object? value) => value switch
    {
        null or DBNull => "NULL",
        bool flag => flag ? "1" : "0",
        string text => Quote(text),
        char character => Quote(character.ToString()),
        DateTimeOffset moment => Quote(moment.ToDb()),
        DateTime moment => Quote(moment.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
        DateOnly day => Quote(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        TimeOnly time => Quote(time.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
        Guid id => Quote(id.ToString("D")),
        double number => Number(number),
        float number => Number(number),
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        sbyte or byte or short or ushort or int or uint or long or ulong
            => Convert.ToString(value, CultureInfo.InvariantCulture)!,
        _ => Quote(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty),
    };

    /// <summary>Renders a <c>VALUES (…)</c> tuple.</summary>
    /// <param name="values">The column values, in order.</param>
    /// <returns>The parenthesised tuple.</returns>
    public static string Row(params object?[] values) =>
        "(" + string.Join(", ", values.Select(Format)) + ")";

    /// <summary>Renders a string literal, doubling single quotes.</summary>
    /// <param name="text">Raw text.</param>
    /// <returns>The quoted literal.</returns>
    public static string Quote(string text) =>
        "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string Number(double number)
    {
        if (!double.IsFinite(number))
        {
            throw new ArgumentOutOfRangeException(
                nameof(number),
                number,
                "SharpCoreDB stores REAL values; NaN and infinity cannot be written.");
        }

        return number.ToString("R", CultureInfo.InvariantCulture);
    }
}
