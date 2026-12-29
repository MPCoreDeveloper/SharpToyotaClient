namespace SharpToyotaClient.Dashboard.Localization;

/// <summary>Cookie-backed UI preferences (theme and locale) with safe defaults.</summary>
public static class UiPreferences
{
    /// <summary>Cookie that stores the selected theme.</summary>
    public const string ThemeCookie = "dashboard.theme";

    /// <summary>Cookie used by ASP.NET Core's request localization middleware.</summary>
    public const string CultureCookie = ".AspNetCore.Culture";

    /// <summary>Available themes, including automatic system preference.</summary>
    public static IReadOnlyList<string> Themes { get; } = ["auto", "dark", "light", "contrast"];

    /// <summary>Returns a valid theme for the current request.</summary>
    public static string GetTheme(HttpContext? context) =>
        NormalizeTheme(context?.Request.Cookies[ThemeCookie]);

    /// <summary>Normalizes an untrusted theme value.</summary>
    public static string NormalizeTheme(string? theme)
    {
        if (string.IsNullOrWhiteSpace(theme))
        {
            return "auto";
        }

        var value = theme.Trim().ToLowerInvariant();
        return Themes.Contains(value) ? value : "auto";
    }

    /// <summary>
    /// Cookie options for UI preferences. <c>Secure</c> follows the request scheme: plain HTTP
    /// standalone deployments keep the preference cookies, while HTTPS (directly or through a
    /// forwarded reverse proxy) still marks them secure.
    /// </summary>
    /// <remarks>
    /// SonarCloud S2092 is suppressed below with justification: forcing <c>Secure</c>
    /// unconditionally would break the preference cookies in plain HTTP Docker deployments on
    /// private networks. HTTPS requests still receive the flag.
    /// </remarks>
    public static CookieOptions CreateCookieOptions(HttpRequest request, DateTimeOffset expires)
    {
        ArgumentNullException.ThrowIfNull(request);

        return new CookieOptions // NOSONAR: Secure follows the request scheme for HTTP Docker deployments
        {
            Expires = expires,
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            Secure = request.IsHttps,
        };
    }

    /// <summary>Only allows same-site, path-relative return URLs.</summary>
    public static string SafeReturnUrl(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)
            || !candidate.StartsWith('/')
            || candidate.StartsWith("//", StringComparison.Ordinal)
            || candidate.Contains('\\', StringComparison.Ordinal)
            || candidate.Contains('\r', StringComparison.Ordinal)
            || candidate.Contains('\n', StringComparison.Ordinal))
        {
            return "/";
        }

        return candidate;
    }
}
