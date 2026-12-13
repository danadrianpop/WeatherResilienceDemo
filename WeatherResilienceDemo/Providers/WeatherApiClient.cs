using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using WeatherResilienceDemo.Domain;

namespace WeatherResilienceDemo.Providers;

public sealed class WeatherApiClient(HttpClient client, IOptions<WeatherProviderOptions> options)
    : WeatherHttpClient(client)
{
    public override WeatherProviderId Id => WeatherProviderId.WeatherApi;

    public override async Task<WeatherReading> GetWeatherAsync(City city, CancellationToken cancellationToken)
    {
        var key = options.Value.WeatherApi.ApiKey;
        RequireKey(key);
        var url = FormattableString.Invariant(
            $"v1/current.json?key={Uri.EscapeDataString(key)}&q={city.Latitude},{city.Longitude}&aqi=no");
        var data = await GetJsonAsync<WeatherApiResponse>(url, cancellationToken);
        return Reading(city, data.Current?.TemperatureC, data.Current?.Humidity,
            data.Current?.WindKph, data.Current?.ObservedEpoch);
    }

    private sealed record WeatherApiResponse(CurrentWeather? Current);
    private sealed record CurrentWeather(
        [property: JsonPropertyName("temp_c")] double? TemperatureC,
        int? Humidity,
        [property: JsonPropertyName("wind_kph")] double? WindKph,
        [property: JsonPropertyName("last_updated_epoch")] long? ObservedEpoch);
}
