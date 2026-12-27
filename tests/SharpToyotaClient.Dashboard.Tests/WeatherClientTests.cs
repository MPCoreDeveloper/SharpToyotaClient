using System.Net;
using System.Text;
using System.Text.Json;
using SharpToyotaClient.Dashboard.Services.Weather;

namespace SharpToyotaClient.Dashboard.Tests;

/// <summary>
/// The Open-Meteo client: URI building, response parsing and error handling. All offline — the HTTP
/// layer is stubbed, so no test ever calls the real weather service.
/// </summary>
public sealed class WeatherClientTests
{
    private const string SampleResponse = """
        {
          "latitude": 52.09,
          "longitude": 5.12,
          "timezone": "UTC",
          "current": { "time": "2026-12-27T21:00", "interval": 900, "temperature_2m": 7.3 }
        }
        """;

    [Fact]
    public void BuildUri_RoundsCoordinatesToTwoDecimals()
    {
        using var client = CreateClient(out _);

        var uri = client.BuildUri(52.0899999, 5.1234567);

        Assert.Equal("https", uri.Scheme);
        Assert.Equal("api.open-meteo.com", uri.Host);
        Assert.Contains("latitude=52.09", uri.Query, StringComparison.Ordinal);
        Assert.Contains("longitude=5.12", uri.Query, StringComparison.Ordinal);
        Assert.Contains("current=temperature_2m", uri.Query, StringComparison.Ordinal);
        Assert.Contains("timezone=UTC", uri.Query, StringComparison.Ordinal);
        // A comma decimal separator (nl-NL/de-DE server locale) would break the request.
        Assert.DoesNotContain("latitude=52,09", uri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildUri_NegativeCoordinatesKeepTheMinusSign()
    {
        using var client = CreateClient(out _);

        var uri = client.BuildUri(-33.86785, -151.20732);

        Assert.Contains("latitude=-33.87", uri.Query, StringComparison.Ordinal);
        Assert.Contains("longitude=-151.21", uri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildUri_UsesAmpersandWhenTheBaseUrlAlreadyHasAQuery()
    {
        using var client = new OpenMeteoWeatherClient(
            new HttpClient(new StubHandler(_ => Json(SampleResponse))),
            logger: null,
            baseUrl: "https://weather.example.test/v1/forecast?apikey=demo");

        var uri = client.BuildUri(51.5, 4.9);

        Assert.Contains("?apikey=demo&latitude=51.5", uri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_ReadsTemperatureAndObservationTime()
    {
        var observation = OpenMeteoWeatherClient.Parse(SampleResponse);

        Assert.Equal(7.3, observation.TempC, 3);
        Assert.Equal(WeatherProviders.OpenMeteo, observation.Source);
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 21, 0, 0, TimeSpan.Zero), observation.ObservedUtc);
    }

    [Fact]
    public void Parse_FallsBackToNowWhenTheTimestampIsMissing()
    {
        var before = DateTimeOffset.UtcNow.AddSeconds(-5);
        var observation = OpenMeteoWeatherClient.Parse("""{"current":{"temperature_2m":-4.5}}""");

        Assert.Equal(-4.5, observation.TempC, 3);
        Assert.InRange(observation.ObservedUtc, before, DateTimeOffset.UtcNow.AddSeconds(5));
    }

    [Theory]
    [InlineData("""{"latitude":52.1}""")]                                              // no current block
    [InlineData("""{"current":{"temperature_2m":"warm"}}""")]                            // not a number
    [InlineData("""{"current":{"time":"2026-12-27T21:00"}}""")]                          // no temperature
    [InlineData("""{"current":{"temperature_2m":-120}}""")]                              // implausible
    [InlineData("""{"current":{"temperature_2m":91}}""")]                                // implausible
    public void Parse_RejectsUnusableBodies(string body)
    {
        Assert.Throws<InvalidOperationException>(() => OpenMeteoWeatherClient.Parse(body));
    }

    [Fact]
    public void Parse_RejectsInvalidJson()
    {
        // JsonDocument throws JsonReaderException (an internal JsonException subclass), so the
        // assertion must accept derived types.
        Assert.ThrowsAny<JsonException>(() => OpenMeteoWeatherClient.Parse("<html>not json</html>"));
    }

    [Fact]
    public async Task GetCurrentAsync_SendsTheRoundedPositionAndReturnsTheObservation()
    {
        using var client = CreateClient(out var handler);

        var observation = await client.GetCurrentAsync(52.0899999, 5.1234567, TestContext.Current.CancellationToken);

        Assert.Equal(7.3, observation.TempC, 3);
        Assert.NotNull(handler.LastRequestUri);
        Assert.Contains("latitude=52.09", handler.LastRequestUri!.Query, StringComparison.Ordinal);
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

    private static OpenMeteoWeatherClient CreateClient(out StubHandler handler)
    {
        handler = new StubHandler(_ => Json(SampleResponse));
        return new OpenMeteoWeatherClient(new HttpClient(handler));
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public Uri? LastRequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequestUri = request.RequestUri;
            return Task.FromResult(responder(request));
        }
    }
}
