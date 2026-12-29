using Microsoft.AspNetCore.Http;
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

    [Theory]
    [InlineData("https", true)]
    [InlineData("http", false)]
    public void Preference_cookie_secure_flag_follows_the_request_scheme(string scheme, bool expectedSecure)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = scheme;
        var expires = DateTimeOffset.UtcNow.AddYears(1);

        var options = UiPreferences.CreateCookieOptions(context.Request, expires);

        Assert.Equal(expectedSecure, options.Secure);
        Assert.True(options.HttpOnly);
        Assert.Equal(SameSiteMode.Lax, options.SameSite);
        Assert.Equal("/", options.Path);
        Assert.Equal(expires, options.Expires);
    }
}
