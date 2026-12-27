using SharpToyotaClient.Dashboard.Localization;

namespace SharpToyotaClient.Dashboard.Tests;

public sealed class UiPreferencesTests
{
    [Theory]
    [InlineData("dark", "dark")]
    [InlineData("LIGHT", "light")]
    [InlineData("contrast", "contrast")]
    [InlineData("unknown", "auto")]
    [InlineData(null, "auto")]
    public void Theme_values_are_normalized(string? input, string expected)
    {
        Assert.Equal(expected, UiPreferences.NormalizeTheme(input));
    }

    [Theory]
    [InlineData("/", "/")]
    [InlineData("/energy?period=90", "/energy?period=90")]
    [InlineData("//evil.example", "/")]
    [InlineData("https://evil.example", "/")]
    [InlineData("/\\evil", "/")]
    [InlineData("/\r\nLocation: x", "/")]
    public void Return_urls_stay_local(string? input, string expected)
    {
        Assert.Equal(expected, UiPreferences.SafeReturnUrl(input));
    }
}
