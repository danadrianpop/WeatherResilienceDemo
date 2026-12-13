using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using WeatherResilienceDemo.Domain;
using WeatherResilienceDemo.Providers;

namespace WeatherResilienceDemo.Tests;

public sealed class ProviderTests
{
    private const string OpenWeatherJson = """
        {"main":{"temp":12.4,"humidity":73},"wind":{"speed":5},"dt":1794744000}
        """;
    private const string WeatherApiJson = """
        {"current":{"temp_c":12.8,"humidity":71,"wind_kph":18.5,"last_updated_epoch":1794744000}}
        """;

    [Theory]
    [InlineData(WeatherProviderId.OpenWeather, 12.4, 73, 18)]
    [InlineData(WeatherProviderId.WeatherApi, 12.8, 71, 18.5)]
    public async Task Provider_responses_map_to_common_units_and_utc(WeatherProviderId id, double temperature, int humidity, double wind)
    {
        var handler = new StubHandler
        {
            Respond = (request, _) =>
            {
                Assert.Equal("https", request.RequestUri!.Scheme);
                Assert.Contains("44.4268", request.RequestUri.Query);
                return Task.FromResult(JsonResponse(id == WeatherProviderId.OpenWeather ? OpenWeatherJson : WeatherApiJson));
            }
        };
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://weather.invalid/") };
        var options = Options.Create(new WeatherProviderOptions
        {
            OpenWeather = new() { ApiKey = "test-key" }, WeatherApi = new() { ApiKey = "test-key" }
        });
        IWeatherProvider provider = id == WeatherProviderId.OpenWeather
            ? new OpenWeatherClient(http, options) : new WeatherApiClient(http, options);
        var result = await provider.GetWeatherAsync(DemoCatalog.Cities[0], CancellationToken.None);
        Assert.Equal(temperature, result.TemperatureC);
        Assert.Equal(humidity, result.HumidityPercent);
        Assert.Equal(wind, result.WindSpeedKph);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1794744000), result.ObservedAtUtc);
        Assert.Equal(TimeSpan.Zero, result.ObservedAtUtc.Offset);
        Assert.Equal(id, result.Provider);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("{\"current\":{\"temp_c\":12,\"humidity\":101,\"wind_kph\":1,\"last_updated_epoch\":100}}")]
    public async Task Invalid_payload_does_not_trigger_retry_or_fallback(string json)
    {
        await using var app = LiveApplication();
        app.WeatherApiHandler.Respond = (_, _) => Task.FromResult(JsonResponse(json));
        using var client = app.Client();
        var response = await app.CompleteAsync(client.GetAsync("/api/weather?mode=live&user=ana"));
        var data = JsonSerializer.Deserialize<WeatherResponse>(await response.Content.ReadAsStringAsync(), TestApplication.Json)!;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(1, app.WeatherApiHandler.Calls);
        Assert.Equal(0, app.OpenWeatherHandler.Calls);
        Assert.False(data.Diagnostics.FallbackUsed);
    }

    [Fact]
    public async Task Authentication_errors_do_not_trigger_retry_or_fallback_and_secrets_are_redacted()
    {
        await using var app = LiveApplication();
        app.WeatherApiHandler.Respond = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
        { Content = new StringContent($"sensitive upstream body {TestApplication.SecretMarker}") });
        using var client = app.Client();
        var response = await app.CompleteAsync(client.GetAsync("/api/weather?mode=live&user=ana"));
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(1, app.WeatherApiHandler.Calls);
        Assert.Equal(0, app.OpenWeatherHandler.Calls);
        Assert.DoesNotContain(TestApplication.SecretMarker, body);
        var state = await client.GetStringAsync("/api/demo/state");
        Assert.DoesNotContain(TestApplication.SecretMarker, state);
        Assert.Contains("\"weatherApiConfigured\":true", state);
        Assert.DoesNotContain(app.Logs.Messages, x => x.Contains(TestApplication.SecretMarker, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Http_429_respects_retry_after_and_uses_same_provider()
    {
        await using var app = LiveApplication();
        var call = 0;
        app.WeatherApiHandler.Respond = (_, _) =>
        {
            if (++call > 1) return Task.FromResult(JsonResponse(WeatherApiJson));
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
            return Task.FromResult(response);
        };
        using var client = app.Client();
        var started = app.Clock.GetUtcNow();
        var response = await app.CompleteAsync(client.GetAsync("/api/weather?mode=live&user=ana"));
        var data = JsonSerializer.Deserialize<WeatherResponse>(await response.Content.ReadAsStringAsync(), TestApplication.Json)!;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, app.WeatherApiHandler.Calls);
        Assert.Equal(0, app.OpenWeatherHandler.Calls);
        Assert.True(app.Clock.GetUtcNow() - started >= TimeSpan.FromSeconds(1));
        Assert.Single(data.Diagnostics.Events, x => x.Type == "retry");
    }

    [Fact]
    public async Task Network_failure_is_retried_and_falls_back_to_reserve()
    {
        await using var app = LiveApplication();
        app.WeatherApiHandler.Respond = (_, _) => throw new HttpRequestException($"unsafe {TestApplication.SecretMarker}");
        app.OpenWeatherHandler.Respond = (_, _) => Task.FromResult(JsonResponse(OpenWeatherJson));
        using var client = app.Client();
        var response = await app.CompleteAsync(client.GetAsync("/api/weather?mode=live&user=ana"));
        var body = await response.Content.ReadAsStringAsync();
        var data = JsonSerializer.Deserialize<WeatherResponse>(body, TestApplication.Json)!;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, app.WeatherApiHandler.Calls);
        Assert.Equal(1, app.OpenWeatherHandler.Calls);
        Assert.True(data.Diagnostics.FallbackUsed);
        Assert.DoesNotContain(TestApplication.SecretMarker, body);
        Assert.DoesNotContain(app.Logs.Messages, x => x.Contains(TestApplication.SecretMarker, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Caller_cancellation_does_not_retry_fallback_or_open_breaker()
    {
        await using var app = LiveApplication();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.WeatherApiHandler.Respond = async (_, token) =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return JsonResponse(WeatherApiJson);
        };
        using var client = app.Client();
        using var cancellation = new CancellationTokenSource();
        var pending = client.GetAsync("/api/weather?mode=live&user=ana", cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(1, app.WeatherApiHandler.Calls);
        Assert.Equal(0, app.OpenWeatherHandler.Calls);
        using var state = JsonDocument.Parse(await client.GetStringAsync("/api/demo/state"));
        Assert.All(state.RootElement.GetProperty("circuits").EnumerateArray(),
            circuit => Assert.Equal("Closed", circuit.GetProperty("state").GetString()));
    }

    private static TestApplication LiveApplication() => new() { ConfigureCredentials = true };
    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}
