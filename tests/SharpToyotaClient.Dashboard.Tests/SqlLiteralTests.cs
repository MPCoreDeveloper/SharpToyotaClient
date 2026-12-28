using SharpToyotaClient.Dashboard.Data;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Pins the SQL literal rendering that the batched write paths depend on.</summary>
/// <remarks>
/// SharpCoreDB's default (Native) dialect parses leniently: measured on 2.3.21 an unterminated string literal is
/// not refused, it is stored. An escaping bug would therefore write wrong data instead of failing, so the
/// renderer is pinned here value by value and round-tripped in <see cref="BatchWriteTests"/>.
/// </remarks>
public sealed class SqlLiteralTests
{
    [Fact]
    public void Nulls_render_as_the_sql_keyword() =>
        Assert.Equal("NULL", SqlLiteral.Format(null));

    [Fact]
    public void DbNull_renders_as_the_sql_keyword() =>
        Assert.Equal("NULL", SqlLiteral.Format(DBNull.Value));

    [Fact]
    public void Booleans_render_as_one_and_zero()
    {
        Assert.Equal("1", SqlLiteral.Format(true));
        Assert.Equal("0", SqlLiteral.Format(false));
    }

    [Fact]
    public void Single_quotes_are_doubled() =>
        Assert.Equal("'O''Brien''s car'", SqlLiteral.Format("O'Brien's car"));

    [Fact]
    public void Quote_leaves_other_characters_alone() =>
        Assert.Equal("'a\nb\t\"c\"'", SqlLiteral.Quote("a\nb\t\"c\""));

    [Fact]
    public void Rows_join_the_rendered_values() =>
        Assert.Equal("('trip-1', 'VIN1', 12.5, NULL)", SqlLiteral.Row("trip-1", "VIN1", 12.5, null));

    [Fact]
    public void Timestamps_use_the_stored_iso_format() =>
        Assert.Equal(
            "'2026-12-20T08:00:00Z'",
            SqlLiteral.Format(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(2))));

    [Fact]
    public void Numbers_are_rendered_culture_invariant() =>
        Assert.Equal("1.5", SqlLiteral.Format(1.5));

    [Fact]
    public void Small_numbers_keep_their_value()
    {
        var text = SqlLiteral.Format(0.000012345);

        Assert.Equal(0.000012345, double.Parse(text, System.Globalization.CultureInfo.InvariantCulture), 12);
    }

    [Fact]
    public void Non_finite_numbers_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SqlLiteral.Format(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => SqlLiteral.Format(double.PositiveInfinity));
    }
}
