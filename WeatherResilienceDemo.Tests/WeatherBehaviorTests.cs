using System.Net;
using System.Text.Json;
using WeatherResilienceDemo.Domain;

namespace WeatherResilienceDemo.Tests;

public sealed class WeatherBehaviorTests
{
    [Fact]
    public async Task Cities_route_returns_the_catalog_as_json()
    {
        await using var app = new TestApplication();
        using var client = app.Client();
        using var response = await client.GetAsync("/api/cities");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var cities = JsonSerializer.Deserialize<City[]>(await response.Content.ReadAsStringAsync(), TestApplication.Json);
        Assert.Equal(new[] { "bucharest", "cluj", "iasi" }, cities!.Select(city => city.Id));
    }

    [Fact]
    public async Task Healthy_request_returns_new_provider_and_one_attempt()
    {
        await using var app = new TestApplication();
        using var client = app.Client();
        var (http, data) = await app.QueryAsync(client);
        Assert.Equal(HttpStatusCode.OK, http.StatusCode);
        Assert.Equal(WeatherProviderId.WeatherApi, data.Weather!.Provider);
        using var json = JsonDocument.Parse(await http.Content.ReadAsStringAsync());
        Assert.Equal("weatherApi", json.RootElement.GetProperty("weather").GetProperty("provider").GetString());
        Assert.Equal("simulated", json.RootElement.GetProperty("diagnostics").GetProperty("mode").GetString());
        Assert.Equal(1, data.Diagnostics.Attempts["WeatherApi"]);
        Assert.False(data.Diagnostics.FallbackUsed);
        Assert.Equal(0, app.WeatherApiHandler.Calls);
        Assert.Equal(0, app.OpenWeatherHandler.Calls);
    }

    [Fact]
    public async Task Retry_recovers_after_two_failures_without_fallback()
    {
        await using var app = new TestApplication();
        using var client = app.Client();
        var (http, data) = await app.QueryAsync(client, "scenario=transient");
        Assert.Equal(HttpStatusCode.OK, http.StatusCode);
        Assert.Equal(3, data.Diagnostics.Attempts["WeatherApi"]);
        Assert.Equal(2, data.Diagnostics.Events.Count(x => x.Type == "retry"));
        Assert.False(data.Diagnostics.FallbackUsed);
        Assert.All(data.Diagnostics.Circuits, x => Assert.Equal("Closed", x.State));
    }

    [Fact]
    public async Task Baseline_has_one_attempt_and_no_fallback_even_if_flag_is_enabled()
    {
        await using var app = new TestApplication();
        using var client = app.Client();
        var (http, data) = await app.QueryAsync(client, "scenario=transient&resilience=false");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, http.StatusCode);
        Assert.Equal(1, data.Diagnostics.Attempts["WeatherApi"]);
        Assert.False(data.Diagnostics.FallbackUsed);
        Assert.DoesNotContain(data.Diagnostics.Events, x => x.Type == "retry");
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.ServiceUnavailable)]
    public async Task Fallback_flag_controls_calls_to_reserve(bool fallback, HttpStatusCode expected)
    {
        await using var app = new TestApplication(fallback: fallback);
        using var client = app.Client();
        var (http, data) = await app.QueryAsync(client, "scenario=unavailable");
        Assert.Equal(expected, http.StatusCode);
        Assert.Equal(fallback, data.Diagnostics.FallbackUsed);
        Assert.Equal(3, data.Diagnostics.Attempts["WeatherApi"]);
        Assert.Equal(fallback, data.Diagnostics.Attempts.ContainsKey("OpenWeather"));
        if (fallback) Assert.Equal(WeatherProviderId.OpenWeather, data.Weather!.Provider);
    }

    [Fact]
    public async Task Slow_provider_times_out_per_attempt_then_falls_back()
    {
        await using var app = new TestApplication();
        using var client = app.Client();
        var (http, data) = await app.QueryAsync(client, "scenario=slow");
        Assert.Equal(HttpStatusCode.OK, http.StatusCode);
        Assert.Equal(3, data.Diagnostics.Events.Count(x => x.Type == "timeout"));
        Assert.True(data.Diagnostics.FallbackUsed);
        Assert.Equal(WeatherProviderId.OpenWeather, data.Weather!.Provider);
    }

    [Fact]
    public async Task Timeout_without_fallback_returns_504()
    {
        await using var app = new TestApplication(fallback: false);
        using var client = app.Client();
        var (http, data) = await app.QueryAsync(client, "scenario=slow");
        Assert.Equal(HttpStatusCode.GatewayTimeout, http.StatusCode);
        Assert.False(data.Diagnostics.FallbackUsed);
    }

    [Fact]
    public async Task Overall_budget_cancels_before_retry_or_fallback()
    {
        await using var app = new TestApplication(configure: options => options.TotalTimeoutSeconds = 0.1);
        using var client = app.Client();
        var (http, data) = await app.QueryAsync(client, "scenario=slow");
        Assert.Equal(HttpStatusCode.GatewayTimeout, http.StatusCode);
        Assert.Contains(data.Diagnostics.Events, x => x.Type == "totalTimeout");
        Assert.False(data.Diagnostics.FallbackUsed);
        Assert.Equal(1, data.Diagnostics.Attempts["WeatherApi"]);
    }

    [Fact]
    public async Task Breaker_counts_logical_failures_skips_B_and_recovers_on_next_probe()
    {
        await using var app = new TestApplication();
        using var client = app.Client();
        for (var i = 0; i < 3; i++)
        {
            var (_, failed) = await app.QueryAsync(client, "scenario=unavailable");
            Assert.True(failed.Diagnostics.FallbackUsed);
            Assert.Equal(3, failed.Diagnostics.Attempts["WeatherApi"]);
        }

        var (_, skipped) = await app.QueryAsync(client, "scenario=healthy");
        Assert.False(skipped.Diagnostics.Attempts.ContainsKey("WeatherApi"));
        Assert.True(skipped.Diagnostics.FallbackUsed);
        Assert.Equal("Open", skipped.Diagnostics.Circuits.Single(x => x.Provider == WeatherProviderId.WeatherApi && x.Mode == WeatherMode.Simulated).State);
        Assert.All(skipped.Diagnostics.Circuits.Where(x => x.Mode == WeatherMode.Live || x.Provider == WeatherProviderId.OpenWeather),
            x => Assert.Equal("Closed", x.State));

        app.Clock.Advance(TimeSpan.FromSeconds(11));
        var (_, recovered) = await app.QueryAsync(client);
        Assert.False(recovered.Diagnostics.FallbackUsed);
        Assert.Contains(recovered.Diagnostics.Events, x => x.Type == "circuitHalfOpen");
        Assert.Contains(recovered.Diagnostics.Events, x => x.Type == "circuitClosed");
        Assert.All(recovered.Diagnostics.Circuits, x => Assert.Equal("Closed", x.State));
    }

    [Fact]
    public async Task Both_providers_unavailable_returns_503_without_recursion()
    {
        await using var app = new TestApplication();
        using var client = app.Client();
        var (http, data) = await app.QueryAsync(client, "scenario=bothUnavailable");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, http.StatusCode);
        Assert.Equal(3, data.Diagnostics.Attempts["WeatherApi"]);
        Assert.Equal(3, data.Diagnostics.Attempts["OpenWeather"]);
        Assert.Single(data.Diagnostics.Events, x => x.Type == "fallback");
    }

    [Fact]
    public async Task Concurrent_requests_keep_their_own_transient_attempts()
    {
        await using var app = new TestApplication();
        using var client = app.Client();
        var requests = Enumerable.Range(0, 3).Select(_ => client.GetAsync("/api/weather?user=ana&scenario=transient")).ToArray();
        var responses = await app.CompleteAsync(Task.WhenAll(requests));
        var ids = new HashSet<string>();
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var data = JsonSerializer.Deserialize<WeatherResponse>(await response.Content.ReadAsStringAsync(), TestApplication.Json)!;
            Assert.Equal(3, data.Diagnostics.Attempts["WeatherApi"]);
            Assert.True(ids.Add(data.Diagnostics.RequestId));
        }
    }

    [Theory]
    [InlineData("city=unknown")]
    [InlineData("mode=99")]
    [InlineData("scenario=99")]
    [InlineData("user=unknown")]
    [InlineData("resilience=maybe")]
    [InlineData("mode=live&scenario=slow")]
    public async Task Invalid_parameters_are_rejected_before_execution(string query)
    {
        await using var app = new TestApplication();
        using var client = app.Client();
        var response = await client.GetAsync($"/api/weather?{query}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, app.WeatherApiHandler.Calls);
        Assert.Equal(0, app.OpenWeatherHandler.Calls);
    }

    [Fact]
    public async Task Live_without_key_is_safe_and_is_not_retried_or_fallen_back()
    {
        await using var app = new TestApplication();
        using var client = app.Client();
        var response = await app.CompleteAsync(client.GetAsync("/api/weather?user=ana&mode=live"));
        var data = JsonSerializer.Deserialize<WeatherResponse>(await response.Content.ReadAsStringAsync(), TestApplication.Json)!;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(1, data.Diagnostics.Attempts["WeatherApi"]);
        Assert.False(data.Diagnostics.FallbackUsed);
        Assert.DoesNotContain(data.Diagnostics.Events, x => x.Type == "retry");
        Assert.Equal(0, app.WeatherApiHandler.Calls);
    }

    [Fact]
    public async Task Production_disables_demo_identity_simulation_and_unprotected_calls()
    {
        await using var app = new TestApplication(environment: "Production");
        using var client = app.Client();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/demo/state")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/weather?mode=simulated")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/weather?user=ana")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/weather?resilience=false")).StatusCode);
    }
}
