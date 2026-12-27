using System.Globalization;
using SharpToyotaClient.Const;
using SharpToyotaClient.Services;
using Xunit;

namespace SharpToyotaClient.Tests;

/// <summary>
/// Regression tests for the headers Toyota's gateway requires on every request.
/// </summary>
/// <remarks>
/// <para>
/// These cover issue #1 ("API does not work anymore due to update in Toyota Cloud"). Toyota
/// started rejecting requests without <c>x-osname</c> on 2026-12-16 and answers with a generic
/// <c>403 {"detailedDescription":"Missing required field: x-osname"}</c> or, depending on the
/// endpoint, a bare <c>403 Forbidden</c>. Because the gateway never tells you <i>which</i> header
/// is missing, the header set is asserted here instead of being discovered in production.
/// </para>
/// <para>
/// The tests are offline: they only inspect the <see cref="HttpRequestMessage"/> that
/// <c>CreateRequest</c> builds and never send it anywhere.
/// </para>
/// </remarks>
public class GatewayHeaderTests
{
    private static MyToyotaClient CreateClient() => new(new ToyotaApiSettings());

    [Theory]
    [InlineData("x-osname")]
    [InlineData("x-appversion")]
    [InlineData("x-region")]
    [InlineData("x-user-region")]
    [InlineData("x-channel")]
    [InlineData("x-brand")]
    [InlineData("x-correlationid")]
    [InlineData("datetime")]
    [InlineData("x-api-key")]
    [InlineData("API_KEY")]
    [InlineData("user-agent")]
    public void CreateRequest_SendsEveryRequiredGatewayHeader(string header)
    {
        using var request = CreateClient().CreateRequest(HttpMethod.Get, "/v1/vehicle/status", "VIN123");

        Assert.True(
            request.Headers.TryGetValues(header, out var values) && values.Any(),
            $"Missing required gateway header '{header}'. Toyota answers such a request with 403 Forbidden.");
    }

    [Fact]
    public void CreateRequest_SendsTheValuesToyotaExpects()
    {
        var settings = new ToyotaApiSettings();
        using var request = new MyToyotaClient(settings).CreateRequest(HttpMethod.Get, "/v1/vehicle/status");

        // x-osname is the header that broke GetVehiclesAsync in issue #1.
        Assert.Equal(Constants.CLIENT_OS_NAME, Single(request, "x-osname"));
        Assert.Equal("Android", Single(request, "x-osname"));
        Assert.Equal(settings.ClientVersion, Single(request, "x-appversion"));
        Assert.Equal(Constants.REGION, Single(request, "x-region"));
        Assert.Equal(Constants.REGION, Single(request, "x-user-region"));
        Assert.Equal("ONEAPP", Single(request, "x-channel"));
        Assert.Equal(Constants.BRAND, Single(request, "x-brand"));
        Assert.Equal("okhttp/4.10.0", Single(request, "user-agent"));
        Assert.Equal(Constants.PUBLIC_API_KEY, Single(request, "x-api-key"));
    }

    [Fact]
    public void CreateRequest_SendsMillisecondTimestampForTheGatewayClockCheck()
    {
        using var request = CreateClient().CreateRequest(HttpMethod.Get, "/v1/vehicle/status");

        var raw = Single(request, "datetime");
        Assert.True(long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var millis));

        var age = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(millis);
        Assert.InRange(age, TimeSpan.FromMinutes(-5), TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void CreateRequest_IncludesVinHeaderOnlyWhenKnown()
    {
        var client = CreateClient();

        using var withVin = client.CreateRequest(HttpMethod.Get, "/v1/vehicle/status", "VIN123");
        Assert.Equal("VIN123", Single(withVin, "vin"));

        using var withoutVin = client.CreateRequest(HttpMethod.Get, "/v2/vehicle/guid");
        Assert.False(withoutVin.Headers.Contains("vin"));
    }

    [Fact]
    public void CreateRequest_OmitsAuthorizationBeforeLogin()
    {
        using var request = CreateClient().CreateRequest(HttpMethod.Get, "/v1/vehicle/status");

        // The OAuth flow itself must go out unauthenticated; a stale/empty bearer would make the
        // token request fail with 401 before the user is ever logged in.
        Assert.False(request.Headers.Contains("authorization"));
    }

    [Fact]
    public void CreateRequest_BuildsAbsoluteUrlFromTheCentralEndpoint()
    {
        var settings = new ToyotaApiSettings();
        using var request = new MyToyotaClient(settings).CreateRequest(HttpMethod.Get, "/v1/vehicle/status");

        Assert.True(request.RequestUri!.IsAbsoluteUri);
        Assert.EndsWith("/v1/vehicle/status", request.RequestUri.PathAndQuery, StringComparison.Ordinal);
    }

    private static string Single(HttpRequestMessage request, string header)
    {
        Assert.True(request.Headers.TryGetValues(header, out var values), $"Missing header '{header}'.");
        return Assert.Single(values!);
    }
}
