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
}
