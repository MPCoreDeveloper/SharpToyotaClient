using System.Net;
using System.Text;
using System.Text.Json;
using SharpToyotaClient.Dashboard.Services.Weather;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>
/// The keyless weather clients and the provider catalog: URI building, response parsing and error
/// handling. All offline — the HTTP layer is stubbed, so no test calls a real weather service.
/// </summary>
public sealed class WeatherClientTests
{
    private const string OpenMeteoBody = """
        {"latitude":52.09,"longitude":5.12,"timezone":"UTC",
         "current":{"time":"2026-12-27T21:00","interval":900,"temperature_2m":7.3}}
        """;

    private const string BrightSkyBody = """
        {"weather":{"timestamp":"2026-12-27T21:00:00+00:00","temperature":6.8,"icon":"partly-cloudy-day"},
         "sources":[{"id":1,"dwd_station_id":"01358"}]}
        """;

    private const string MetNoBody = """
        {"type":"Feature","geometry":{"type":"Point","coordinates":[5.12,52.09,10]},
         "properties":{"meta":{"updated_at":"2026-12-27T20:00:00Z"},
         "timeseries":[{"time":"2026-12-27T21:00:00Z",
           "data":{"instant":{"details":{"air_temperature":5.4}}}}]}}
        """;

    [Theory]
    [InlineData(WeatherProviders.OpenMeteo)]
    [InlineData(WeatherProviders.BrightSky)]
    [InlineData(WeatherProviders.MetNo)]
    public void BuildUri_RoundsCoordinatesAndKeepsTheInvariantDecimalPoint(string provider)
    {
        using var client = CreateClient(provider);

        var uri = client.BuildUri(52.0899999, 5.1234567);

        Assert.Equal("https", uri.Scheme);
        Assert.Contains("52.09", uri.Query, StringComparison.Ordinal);
        Assert.Contains("5.12", uri.Query, StringComparison.Ordinal);
        // A comma decimal separator (nl-NL/de-DE server locale) would break the request.
        Assert.DoesNotContain("52,09", uri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildUri_UsesTheProviderSpecificParameterNames()
    {
        using var openMeteo = CreateClient(WeatherProviders.OpenMeteo);
        Assert.Contains("latitude=52.09", openMeteo.BuildUri(52.09, 5.12).Query, StringComparison.Ordinal);
        Assert.Contains("current=temperature_2m", openMeteo.BuildUri(52.09, 5.12).Query, StringComparison.Ordinal);

        using var brightSky = CreateClient(WeatherProviders.BrightSky);
        Assert.Contains("lat=52.09", brightSky.BuildUri(52.09, 5.12).Query, StringComparison.Ordinal);
        Assert.Equal("/current_weather", brightSky.BuildUri(52.09, 5.12).AbsolutePath);

        using var metNo = CreateClient(WeatherProviders.MetNo);
        Assert.Equal("api.met.no", metNo.BuildUri(52.09, 5.12).Host);
        Assert.Contains("locationforecast", metNo.BuildUri(52.09, 5.12).AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildUri_NegativeCoordinatesKeepTheMinusSign()
    {
        using var client = CreateClient(WeatherProviders.OpenMeteo);

        var uri = client.BuildUri(-33.86785, -151.20732);

        Assert.Contains("-33.87", uri.Query, StringComparison.Ordinal);
        Assert.Contains("-151.21", uri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildUri_UsesAmpersandWhenTheBaseUrlAlreadyHasAQuery()
    {
        using var client = new OpenMeteoWeatherClient(
            new HttpClient(new StubHandler(_ => Json(OpenMeteoBody))),
            logger: null,
            baseUrl: "https://weather.example.test/v1/forecast?apikey=demo");

        Assert.Contains("?apikey=demo&latitude=51.5", client.BuildUri(51.5, 4.9).Query, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(WeatherProviders.OpenMeteo, OpenMeteoBody, 7.3, "2026-12-27T21:00:00+00:00")]
    [InlineData(WeatherProviders.BrightSky, BrightSkyBody, 6.8, "2026-12-27T21:00:00+00:00")]
    [InlineData(WeatherProviders.MetNo, MetNoBody, 5.4, "2026-12-27T21:00:00+00:00")]
    public void Parse_ReadsTemperatureAndObservationTime(string provider, string body, double expected, string expectedTime)
    {
        using var client = CreateClient(provider);

        var observation = client.Parse(body);

        Assert.Equal(expected, observation.TempC, 3);
        Assert.Equal(provider, observation.Source);
        Assert.Equal(DateTimeOffset.Parse(expectedTime, System.Globalization.CultureInfo.InvariantCulture), observation.ObservedUtc);
    }

    [Fact]
    public void Parse_FallsBackToNowWhenTheTimestampIsMissing()
    {
        using var client = CreateClient(WeatherProviders.OpenMeteo);
        var before = DateTimeOffset.UtcNow.AddSeconds(-5);

        var observation = client.Parse("""{"current":{"temperature_2m":-4.5}}""");

        Assert.Equal(-4.5, observation.TempC, 3);
        Assert.InRange(observation.ObservedUtc, before, DateTimeOffset.UtcNow.AddSeconds(5));
    }

    [Theory]
    [InlineData("""{"latitude":52.1}""")]                              // no current block
    [InlineData("""{"current":{"temperature_2m":"warm"}}""")]          // not a number
    [InlineData("""{"current":{"time":"2026-12-27T21:00"}}""")]        // no temperature
    [InlineData("""{"current":{"temperature_2m":-120}}""")]            // implausible
    [InlineData("""{"current":{"temperature_2m":91}}""")]              // implausible
    public void Parse_RejectsUnusableBodies(string body)
    {
        using var client = CreateClient(WeatherProviders.OpenMeteo);

        Assert.Throws<InvalidOperationException>(() => client.Parse(body));
    }

    [Fact]
    public void Parse_RejectsAnEmptyMetNoTimeseries()
    {
        using var client = CreateClient(WeatherProviders.MetNo);

        Assert.Throws<InvalidOperationException>(
            () => client.Parse("""{"properties":{"timeseries":[]}}"""));
    }

    [Fact]
    public void Parse_RejectsAnEmptyBrightSkyPayload()
    {
        using var client = CreateClient(WeatherProviders.BrightSky);

        Assert.Throws<InvalidOperationException>(() => client.Parse("""{"weather":{}}"""));
    }

    [Fact]
    public void Parse_RejectsInvalidJson()
    {
        using var client = CreateClient(WeatherProviders.OpenMeteo);

        // JsonDocument throws JsonReaderException (an internal JsonException subclass), so the
        // assertion must accept derived types.
        Assert.ThrowsAny<JsonException>(() => client.Parse("<html>not json</html>"));
    }

    [Fact]
    public async Task GetCurrentAsync_SendsTheRoundedPositionAndReturnsTheObservation()
    {
        using var client = CreateClient(WeatherProviders.OpenMeteo, out var handler);

        var observation = await client.GetCurrentAsync(52.0899999, 5.1234567, TestContext.Current.CancellationToken);

        Assert.Equal(7.3, observation.TempC, 3);
        Assert.NotNull(handler.LastRequestUri);
        Assert.Contains("latitude=52.09", handler.LastRequestUri!.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetCurrentAsync_SendsTheUserAgentMetNoRequires()
    {
        using var client = CreateClient(WeatherProviders.MetNo, out var handler);

        await client.GetCurrentAsync(52.09, 5.12, TestContext.Current.CancellationToken);

        Assert.Equal(MetNoWeatherClient.UserAgent, handler.LastUserAgent);
    }

    [Fact]
    public async Task GetCurrentAsync_ThrowsOnErrorStatus()
    {
        using var client = new OpenMeteoWeatherClient(
            new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests))));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => client.GetCurrentAsync(52.09, 5.12, TestContext.Current.CancellationToken));

        Assert.Contains("429", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(WeatherProviders.OpenMeteo, false)]
    [InlineData(WeatherProviders.BrightSky, false)]
    [InlineData(WeatherProviders.MetNo, false)]
    [InlineData(WeatherProviders.Knmi, true)]
    [InlineData(WeatherProviders.OpenWeatherMap, true)]
    public void RequiresApiKey_IsTrueOnlyForTheKeyedProviders(string provider, bool expected)
    {
        Assert.Equal(expected, WeatherProviders.RequiresApiKey(provider));
    }

    [Fact]
    public void All_ListsEveryProviderOnceWithMetadata()
    {
        var all = WeatherProviders.All;

        Assert.Equal(5, all.Count);
        Assert.Equal(all.Count, all.Select(info => info.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.All(all, info =>
        {
            Assert.False(string.IsNullOrWhiteSpace(info.DisplayName));
            Assert.StartsWith("https://", info.DocsUrl, StringComparison.Ordinal);
            Assert.Equal(info.Key, WeatherProviders.Normalize(info.Key));
        });
    }

    [Fact]
    public void Registry_ResolvesTheConfiguredProviderAndIgnoresOff()
    {
        using var openMeteo = CreateClient(WeatherProviders.OpenMeteo);
        using var brightSky = CreateClient(WeatherProviders.BrightSky);
        using var metNo = CreateClient(WeatherProviders.MetNo);
        var registry = new AmbientWeatherRegistry(
        [
            openMeteo,
            brightSky,
            metNo,
            new StubClient(WeatherProviders.OpenWeatherMap),
        ]);

        Assert.Same(openMeteo, registry.Resolve(WeatherProviders.OpenMeteo));
        Assert.Same(brightSky, registry.Resolve("Bright_Sky"));
        Assert.Same(metNo, registry.Resolve("metno"));
        Assert.Equal(4, registry.Available.Count);
        Assert.Null(registry.Resolve(WeatherProviders.Off));
        Assert.Null(registry.Resolve(null));
        Assert.Null(registry.Resolve("no-such-provider"));
    }

    private static WeatherClientBase CreateClient(string provider)
    {
        var handler = new StubHandler(_ => Json(BodyFor(provider)));
        return Create(provider, handler);
    }

    private static WeatherClientBase CreateClient(string provider, out StubHandler handler)
    {
        handler = new StubHandler(_ => Json(BodyFor(provider)));
        return Create(provider, handler);
    }

    private static WeatherClientBase Create(string provider, StubHandler handler) => provider switch
    {
        WeatherProviders.OpenMeteo => new OpenMeteoWeatherClient(new HttpClient(handler)),
        WeatherProviders.BrightSky => new BrightSkyWeatherClient(new HttpClient(handler)),
        WeatherProviders.MetNo => new MetNoWeatherClient(new HttpClient(handler)),
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Keyless test client expected."),
    };

    private static string BodyFor(string provider) => provider switch
    {
        WeatherProviders.OpenMeteo => OpenMeteoBody,
        WeatherProviders.BrightSky => BrightSkyBody,
        WeatherProviders.MetNo => MetNoBody,
        _ => "{}",
    };

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public Uri? LastRequestUri { get; private set; }

        public string? LastUserAgent { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequestUri = request.RequestUri;
            LastUserAgent = request.Headers.TryGetValues("User-Agent", out var values)
                ? values.FirstOrDefault()
                : null;

            return Task.FromResult(responder(request));
        }
    }

    private sealed class StubClient(string name) : IAmbientWeatherClient
    {
        public string Name => name;

        public Task<WeatherObservation> GetCurrentAsync(
            double latitude,
            double longitude,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new WeatherObservation(1, DateTimeOffset.UtcNow, name));
    }
}
