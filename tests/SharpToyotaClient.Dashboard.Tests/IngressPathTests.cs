using Microsoft.AspNetCore.Http;
using SharpToyotaClient.Dashboard.Security;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>Home Assistant ingress and reverse-proxy path-base handling.</summary>
public sealed class IngressPathTests
{
    [Theory]
    [InlineData("/api/hassio_ingress/abc", "/api/hassio_ingress/abc")]
    [InlineData("/api/hassio_ingress/abc/", "/api/hassio_ingress/abc")]
    [InlineData("/toyota", "/toyota")]
    public void Valid_prefixes_are_normalized(string candidate, string expected)
    {
        Assert.True(IngressPath.TryNormalize(candidate, out var pathBase));
        Assert.Equal(expected, pathBase.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("api/hassio_ingress/abc")]
    [InlineData("//evil.example")]
    [InlineData("/api/../secret")]
    [InlineData("/api?next=/")]
    [InlineData("/api#fragment")]
    [InlineData("/api\\evil")]
    public void Invalid_prefixes_are_rejected(string? candidate)
    {
        Assert.False(IngressPath.TryNormalize(candidate, out _));
    }

    [Fact]
    public void Apply_uses_the_forwarded_prefix_and_strips_it_from_the_path()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[IngressPath.ForwardedPrefixHeader] = "/api/hassio_ingress/token";
        context.Request.Path = "/api/hassio_ingress/token/settings";

        IngressPath.Apply(context.Request);

        Assert.Equal("/api/hassio_ingress/token", context.Request.PathBase.Value);
        Assert.Equal("/settings", context.Request.Path.Value);
    }

    [Fact]
    public void Apply_keeps_a_path_that_the_proxy_already_stripped()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[IngressPath.LegacyIngressPathHeader] = "/api/hassio_ingress/token/";
        context.Request.Path = "/energy";

        IngressPath.Apply(context.Request);

        Assert.Equal("/api/hassio_ingress/token", context.Request.PathBase.Value);
        Assert.Equal("/energy", context.Request.Path.Value);
    }

    [Fact]
    public void Current_header_wins_over_the_legacy_header()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[IngressPath.ForwardedPrefixHeader] = "/current";
        context.Request.Headers[IngressPath.LegacyIngressPathHeader] = "/legacy";
        context.Request.Path = "/";

        IngressPath.Apply(context.Request);

        Assert.Equal("/current", context.Request.PathBase.Value);
    }

    [Fact]
    public void Existing_path_base_is_not_overwritten()
    {
        var context = new DefaultHttpContext();
        context.Request.PathBase = "/already";
        context.Request.Headers[IngressPath.ForwardedPrefixHeader] = "/new";
        context.Request.Path = "/";

        IngressPath.Apply(context.Request);

        Assert.Equal("/already", context.Request.PathBase.Value);
    }

    [Theory]
    [InlineData("/login", "/api/hassio_ingress/token/login")]
    [InlineData("/unlock?error=1", "/api/hassio_ingress/token/unlock?error=1")]
    [InlineData("/api/hassio_ingress/token/settings", "/api/hassio_ingress/token/settings")]
    public void Combine_keeps_redirects_inside_the_prefix(string path, string expected)
    {
        var context = new DefaultHttpContext();
        context.Request.PathBase = "/api/hassio_ingress/token";

        Assert.Equal(expected, IngressPath.Combine(context.Request, path));
    }
}
