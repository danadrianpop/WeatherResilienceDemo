using System.Net;
using System.Text.Json;
using WeatherResilienceDemo.Domain;

namespace WeatherResilienceDemo.Tests;

public sealed class FeatureManagementTests
{
    [Fact]
    public async Task Disabled_flag_selects_original_provider()
    {
        await using var app = new TestApplication(useNewProvider: false);
        using var client = app.Client();
        var (http, data) = await app.QueryAsync(client, "scenario=unavailable");
        Assert.Equal(HttpStatusCode.OK, http.StatusCode);
        Assert.Equal(WeatherProviderId.OpenWeather, data.Diagnostics.SelectedProvider);
        Assert.False(data.Diagnostics.Features.NewProviderV2);
        Assert.False(data.Diagnostics.FallbackUsed);
        Assert.False(data.Diagnostics.Attempts.ContainsKey("WeatherApi"));
    }

    [Theory]
    [InlineData(0, WeatherProviderId.OpenWeather)]
    [InlineData(100, WeatherProviderId.WeatherApi)]
    public async Task Percentage_extremes_have_deterministic_outcomes(int percentage, WeatherProviderId expected)
    {
        await using var app = new TestApplication(filter: "Microsoft.Percentage", percentage: percentage);
        using var client = app.Client();
        var (_, data) = await app.QueryAsync(client, "scenario=transient");
        Assert.Equal(expected, data.Diagnostics.SelectedProvider);
        if (expected == WeatherProviderId.WeatherApi)
        {
            Assert.Equal(3, data.Diagnostics.Attempts["WeatherApi"]);
            Assert.False(data.Diagnostics.Attempts.ContainsKey("OpenWeather"));
        }
    }

    [Theory]
    [InlineData("ana", WeatherProviderId.WeatherApi)]
    [InlineData("visitor", WeatherProviderId.OpenWeather)]
    public async Task Targeting_uses_server_side_group_membership(string user, WeatherProviderId expected)
    {
        await using var app = new TestApplication(filter: "Microsoft.Targeting", percentage: 0);
        using var client = app.Client();
        for (var i = 0; i < 3; i++)
        {
            var response = await app.CompleteAsync(client.GetAsync($"/api/weather?user={user}"));
            var data = JsonSerializer.Deserialize<WeatherResponse>(await response.Content.ReadAsStringAsync(), TestApplication.Json)!;
            Assert.Equal(expected, data.Diagnostics.SelectedProvider);
            Assert.Equal(user, data.Diagnostics.User);
        }
    }

    [Fact]
    public async Task Default_demo_identity_matches_targeting_context()
    {
        await using var app = new TestApplication(filter: "Microsoft.Targeting", percentage: 0);
        using var client = app.Client();
        var response = await app.CompleteAsync(client.GetAsync("/api/weather"));
        var data = JsonSerializer.Deserialize<WeatherResponse>(await response.Content.ReadAsStringAsync(), TestApplication.Json)!;
        Assert.Equal("ana", data.Diagnostics.User);
        Assert.Equal(WeatherProviderId.WeatherApi, data.Diagnostics.SelectedProvider);
    }

    [Fact]
    public async Task Reloading_feature_json_changes_next_request_without_restarting_host()
    {
        var featureFile = Path.Combine(Path.GetTempPath(), $"weather-flags-{Guid.NewGuid():N}.json");
        try
        {
            await WriteFlagsAsync(featureFile, false);
            await using var app = new TestApplication(featureFile: featureFile);
            using var client = app.Client();
            var (_, before) = await app.QueryAsync(client);
            Assert.Equal(WeatherProviderId.OpenWeather, before.Diagnostics.SelectedProvider);

            await WriteFlagsAsync(featureFile, true);
            WeatherResponse? after = null;
            for (var i = 0; i < 60; i++)
            {
                var (_, current) = await app.QueryAsync(client);
                after = current;
                if (current.Diagnostics.Features.NewProviderV2) break;
                await Task.Delay(50);
            }
            Assert.NotNull(after);
            Assert.True(after.Diagnostics.Features.NewProviderV2);
            Assert.Equal(WeatherProviderId.WeatherApi, after.Diagnostics.SelectedProvider);
        }
        finally { File.Delete(featureFile); }
    }

    private static Task WriteFlagsAsync(string path, bool enabled) => File.WriteAllTextAsync(path,
        JsonSerializer.Serialize(new
        {
            feature_management = new
            {
                feature_flags = new[]
                {
                    new { id = "NewProviderV2", enabled },
                    new { id = "EnableFallbackProvider", enabled = true }
                }
            }
        }));
}
