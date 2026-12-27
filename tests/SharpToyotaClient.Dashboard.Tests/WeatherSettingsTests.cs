using System.Net;
using System.Text;
using SharpToyotaClient.Dashboard.Data;
using SharpToyotaClient.Dashboard.Services.Weather;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>
/// Ambient-temperature settings: precedence, clamping and the encrypted OpenWeatherMap key.
/// Uses the real (temporary) SharpCoreDB engine, no network.
/// </summary>
public sealed class WeatherSettingsTests : IAsyncLifetime
{
    private readonly TestDatabase _db = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _db.DisposeAsync();

    [Fact]
    public async Task Defaults_AreOffUntilSomethingIsConfigured()
    {
        var settings = await _db.WeatherSettings.GetAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WeatherProviders.Off, settings.Provider);
        Assert.False(settings.IsEnabled);
        Assert.Null(settings.Latitude);
        Assert.Null(settings.Longitude);
        Assert.Equal(30, settings.CacheMinutes);
        Assert.False(settings.HasApiKey);
    }

    [Fact]
    public async Task Save_RoundTripsTheProviderPositionAndCache()
    {
        await _db.WeatherSettings.SaveAsync(
            new WeatherSettingsInput(WeatherProviders.BrightSky, 52.0907, 5.1214, 45),
            TestContext.Current.CancellationToken);

        var settings = await _db.WeatherSettings.GetAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WeatherProviders.BrightSky, settings.Provider);
        Assert.True(settings.IsEnabled);
        Assert.Equal(52.0907, settings.Latitude!.Value, 4);
        Assert.Equal(5.1214, settings.Longitude!.Value, 4);
        Assert.Equal(45, settings.CacheMinutes);
    }

    [Theory]
    [InlineData(1, WeatherProbe.MinCacheMinutes)]
    [InlineData(100000, WeatherProbe.MaxCacheMinutes)]
    public async Task Save_ClampsTheCacheWindow(int requested, int expected)
    {
        await _db.WeatherSettings.SaveAsync(
            new WeatherSettingsInput(WeatherProviders.OpenMeteo, null, null, requested),
            TestContext.Current.CancellationToken);

        var settings = await _db.WeatherSettings.GetAsync(TestContext.Current.CancellationToken);

        Assert.Equal(expected, settings.CacheMinutes);
    }

    [Fact]
    public async Task Save_DropsAnImplausiblePosition()
    {
        await _db.WeatherSettings.SaveAsync(
            new WeatherSettingsInput(WeatherProviders.OpenMeteo, 0, 0, 30),
            TestContext.Current.CancellationToken);

        var settings = await _db.WeatherSettings.GetAsync(TestContext.Current.CancellationToken);

        Assert.Null(settings.Latitude);
        Assert.Null(settings.Longitude);
    }

    [Fact]
    public async Task ApiKey_CanBeStoredAndRemoved()
    {
        await _db.WeatherSettings.SetApiKeyAsync("openweathermap", "  secret-key  ", TestContext.Current.CancellationToken);

        Assert.True(await _db.WeatherSettings.HasApiKeyAsync("openweathermap", TestContext.Current.CancellationToken));
        Assert.Equal(
            "secret-key",
            await _db.WeatherSettings.GetApiKeyAsync("openweathermap", TestContext.Current.CancellationToken));

        await _db.WeatherSettings.SetApiKeyAsync("openweathermap", null, TestContext.Current.CancellationToken);

        Assert.False(await _db.WeatherSettings.HasApiKeyAsync("openweathermap", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ApiKeys_AreScopedPerProvider()
    {
        await _db.WeatherSettings.SetApiKeyAsync("knmi", "knmi-key", TestContext.Current.CancellationToken);

        Assert.True(await _db.WeatherSettings.HasApiKeyAsync("knmi", TestContext.Current.CancellationToken));
        Assert.False(await _db.WeatherSettings.HasApiKeyAsync("openweathermap", TestContext.Current.CancellationToken));
        Assert.Equal("knmi-key", await _db.WeatherSettings.GetApiKeyAsync("KNMI", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OpenWeatherMap_WithoutAKey_FailsBeforeAnyHttpCall()
    {
        var handler = new CountingHandler();
        using var client = new OpenWeatherMapWeatherClient(
            new HttpClient(handler),
            _db.WeatherSettings);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GetCurrentAsync(52.09, 5.12, TestContext.Current.CancellationToken));

        Assert.Contains("API key", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Knmi_WithoutAKey_FailsBeforeAnyHttpCall()
    {
        var handler = new CountingHandler();
        using var client = new KnmiWeatherClient(new HttpClient(handler), _db.WeatherSettings);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GetCurrentAsync(52.09, 5.12, TestContext.Current.CancellationToken));

        Assert.Contains("KNMI needs an API key", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Knmi_SendsTheKeyAndReadsTheCoverageJson()
    {
        await _db.WeatherSettings.SetApiKeyAsync("knmi", "knmi-test-key", TestContext.Current.CancellationToken);
        const string body = """
            {"type":"Coverage","domain":{"type":"Domain","domainType":"PointSeries",
             "axes":{"x":{"values":[5.12]},"y":{"values":[52.09]},
             "t":{"values":["2026-12-27T21:30:00Z"]}}},
             "parameters":{"ta":{"type":"Parameter","unit":{"symbol":"°C"}}},
             "ranges":{"ta":{"type":"NdArray","axisNames":["t"],"shape":[1],"values":[6.4]}}}
            """;
        var handler = new CountingHandler(body);
        using var client = new KnmiWeatherClient(new HttpClient(handler), _db.WeatherSettings);

        var observation = await client.GetCurrentAsync(52.0899999, 5.1234567, TestContext.Current.CancellationToken);

        Assert.Equal(6.4, observation.TempC, 3);
        Assert.Equal(WeatherProviders.Knmi, observation.Source);
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 21, 30, 0, TimeSpan.Zero), observation.ObservedUtc);
        Assert.Equal("knmi-test-key", handler.LastAuthorization);
        Assert.NotNull(handler.LastRequestUri);
        // EDR uses WKT POINT(x y): longitude first. The space is %20 on the wire.
        var query = Uri.UnescapeDataString(handler.LastRequestUri!.Query);
        Assert.Contains("coords=POINT(5.12 52.09)", query, StringComparison.Ordinal);
        Assert.Contains("parameter-name=ta", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Knmi_ReportsANullStationValueClearly()
    {
        await _db.WeatherSettings.SetApiKeyAsync("knmi", "knmi-test-key", TestContext.Current.CancellationToken);
        const string body = """
            {"domain":{"axes":{"t":{"values":["2026-12-27T21:30:00Z"]}}},
             "ranges":{"ta":{"values":[null]}}}
            """;
        using var client = new KnmiWeatherClient(
            new HttpClient(new CountingHandler(body)),
            _db.WeatherSettings);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GetCurrentAsync(52.09, 5.12, TestContext.Current.CancellationToken));

        Assert.Contains("ta", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenWeatherMap_SendsTheStoredKeyAndParsesTheTemperature()
    {
        await _db.WeatherSettings.SetApiKeyAsync(
            WeatherProviders.OpenWeatherMap,
            "abc 123",
            TestContext.Current.CancellationToken);
        var handler = new CountingHandler("""{"main":{"temp":4.25},"dt":1798416000}""");
        using var client = new OpenWeatherMapWeatherClient(
            new HttpClient(handler),
            _db.WeatherSettings);

        var observation = await client.GetCurrentAsync(52.0899999, 5.1234567, TestContext.Current.CancellationToken);

        Assert.Equal(4.3, observation.TempC, 3);
        Assert.Equal(WeatherProviders.OpenWeatherMap, observation.Source);
        Assert.NotNull(handler.LastRequestUri);
        Assert.Contains("lat=52.09", handler.LastRequestUri!.Query, StringComparison.Ordinal);
        Assert.Contains("units=metric", handler.LastRequestUri.Query, StringComparison.Ordinal);
        // The space must be escaped, not turned into an extra query parameter.
        Assert.Contains("appid=abc%20123", handler.LastRequestUri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public void OpenWeatherMap_EscapesAKeyThatLooksLikeAQueryString()
    {
        using var client = new OpenWeatherMapWeatherClient(
            new HttpClient(new CountingHandler()),
            _db.WeatherSettings);

        var uri = client.BuildRequestUri(52.09, 5.12, "a&b=c");

        Assert.Contains("appid=a%26b%3Dc", uri.Query, StringComparison.Ordinal);
        Assert.DoesNotContain("appid=a&b=c", uri.Query, StringComparison.Ordinal);
    }

    private sealed class CountingHandler(string? body = null) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public Uri? LastRequestUri { get; private set; }

        public string? LastAuthorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            LastRequestUri = request.RequestUri;
            LastAuthorization = request.Headers.TryGetValues("Authorization", out var values)
                ? values.FirstOrDefault()
                : null;

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body ?? "{}", Encoding.UTF8, "application/json"),
            });
        }
    }
}
