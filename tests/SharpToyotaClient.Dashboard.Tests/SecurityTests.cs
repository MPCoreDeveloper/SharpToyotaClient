using Microsoft.AspNetCore.Http;
using SharpToyotaClient.Dashboard;
using SharpToyotaClient.Dashboard.Security;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Password comparison and option semantics.</summary>
public sealed class SecurityTests
{
    [Fact]
    public void Matching_password_is_accepted()
    {
        Assert.True(DashboardAuth.Matches("correct horse battery staple", "correct horse battery staple"));
    }

    [Theory]
    [InlineData("secret", "Secret")]
    [InlineData("secret", "secret ")]
    [InlineData("secret", "")]
    [InlineData("", "")]
    public void Non_matching_passwords_are_rejected(string expected, string supplied)
    {
        Assert.False(DashboardAuth.Matches(expected, supplied));
    }

    [Fact]
    public void Login_is_only_required_when_a_password_is_configured()
    {
        var open = new DashboardOptions { DatabasePassword = "db" };
        var locked = new DashboardOptions { DatabasePassword = "db", DashboardPassword = "ui" };

        Assert.False(open.RequiresLogin);
        Assert.True(locked.RequiresLogin);
    }

    [Fact]
    public void Database_path_is_built_from_the_data_directory()
    {
        var options = new DashboardOptions
        {
            DataDirectory = Path.Combine("var", "lib", "toyota"),
            DatabaseFileName = "x.scdb",
        };

        Assert.Equal(Path.Combine("var", "lib", "toyota", "x.scdb"), options.DatabasePath);
    }

    [Theory]
    [InlineData("/toyota-login", true)]
    [InlineData("/login", true)]
    [InlineData("/unlock", true)]
    [InlineData("/healthz", true)]
    [InlineData("/_framework/blazor.web.js", true)]
    [InlineData("/api/vehicles", true)]
    [InlineData("/", false)]
    [InlineData("/trips", false)]
    [InlineData("/settings", false)]
    public void First_run_gate_redirects_app_pages_until_toyota_credentials_exist(string path, bool allowed)
    {
        Assert.Equal(allowed, ToyotaOnboardingGate.AllowsWithoutCredentials(new PathString(path)));
    }

    [Fact]
    public void Https_upgrade_policy_adds_the_directive_on_https()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Response.Headers["Content-Security-Policy"] = "default-src 'self'";

        new HttpsUpgradeInsecureRequestsPolicy().Apply(context.Response);

        Assert.Equal(
            "default-src 'self'; upgrade-insecure-requests",
            context.Response.Headers["Content-Security-Policy"].ToString());
    }

    [Fact]
    public void Https_upgrade_policy_leaves_plain_http_csp_untouched()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "http";
        context.Response.Headers["Content-Security-Policy"] = "default-src 'self'";

        new HttpsUpgradeInsecureRequestsPolicy().Apply(context.Response);

        Assert.Equal(
            "default-src 'self'",
            context.Response.Headers["Content-Security-Policy"].ToString());
    }

    [Fact]
    public void Https_upgrade_policy_does_not_duplicate_the_directive()
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; upgrade-insecure-requests";

        new HttpsUpgradeInsecureRequestsPolicy().Apply(context.Response);

        Assert.Equal(
            "default-src 'self'; upgrade-insecure-requests",
            context.Response.Headers["Content-Security-Policy"].ToString());
    }
}
