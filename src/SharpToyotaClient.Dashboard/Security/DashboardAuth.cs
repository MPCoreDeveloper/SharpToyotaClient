using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;

namespace SharpToyotaClient.Dashboard.Security;

/// <summary>
/// Optional single-password protection for the dashboard.
/// </summary>
/// <remarks>
/// When <c>DASHBOARD_PASSWORD</c> is set the UI and the JSON API require a cookie-backed login; when
/// it is not set the dashboard runs open on the trusted network (the reference project behaves the
/// same way). The password is compared in constant time against a SHA-256 digest.
/// </remarks>
public static class DashboardAuth
{
    /// <summary>Claim type used for the single dashboard user.</summary>
    public const string UserClaimType = "dashboard_user";

    /// <summary>Registers cookie authentication; safe to call even when login is not required.</summary>
    public static IServiceCollection AddDashboardAuthentication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.LoginPath = "/login";
                options.LogoutPath = "/auth/logout";
                options.AccessDeniedPath = "/login";
                options.Cookie.Name = "toyota-dashboard";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.ExpireTimeSpan = TimeSpan.FromHours(12);
                options.SlidingExpiration = true;
            });

        services.AddAuthorization();
        services.AddCascadingAuthenticationState();

        return services;
    }

    /// <summary>Maps the login and logout endpoints.</summary>
    public static IEndpointRouteBuilder MapDashboardAuthEndpoints(
        this IEndpointRouteBuilder endpoints,
        IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var options = services.GetRequiredService<IOptions<DashboardOptions>>().Value;

        endpoints.MapPost("/auth/login", async (HttpContext context, IFormCollection form) =>
        {
            var returnUrl = IngressPath.Combine(context.Request, SafeReturnUrl(form["returnUrl"].ToString()));
            if (!options.RequiresLogin)
            {
                return Results.Redirect(returnUrl);
            }

            var submitted = form["password"].ToString();
            if (!Matches(options.DashboardPassword, submitted))
            {
                return Results.Redirect(IngressPath.Combine(
                    context.Request,
                    $"/login?error=1&returnUrl={Uri.EscapeDataString(returnUrl)}"));
            }

            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "dashboard"), new Claim(UserClaimType, "true")],
                CookieAuthenticationDefaults.AuthenticationScheme);

            await context.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identity),
                new AuthenticationProperties { IsPersistent = true }).ConfigureAwait(false);

            return Results.Redirect(returnUrl);
        }).DisableAntiforgery().AllowAnonymous();

        endpoints.MapPost("/auth/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
            return Results.Redirect(IngressPath.Combine(
                context.Request,
                options.RequiresLogin ? "/login" : "/"));
        }).DisableAntiforgery();

        return endpoints;
    }

    /// <summary>Constant-time comparison against the configured password.</summary>
    public static bool Matches(string expected, string supplied)
    {
        if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(supplied))
        {
            return false;
        }

        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        var suppliedHash = SHA256.HashData(Encoding.UTF8.GetBytes(supplied));

        return CryptographicOperations.FixedTimeEquals(expectedHash, suppliedHash);
    }

    private static string SafeReturnUrl(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate) || !candidate.StartsWith('/') || candidate.StartsWith("//", StringComparison.Ordinal))
        {
            return "/";
        }

        return candidate;
    }
}
