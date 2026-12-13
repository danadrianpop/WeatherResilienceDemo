using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using WeatherResilienceDemo.Domain;

namespace WeatherResilienceDemo.Providers;

public sealed class OpenWeatherClient(HttpClient client, IOptions<WeatherProviderOptions> options)
    : WeatherHttpClient(client)
{
    public override WeatherProviderId Id => WeatherProviderId.OpenWeather;

    public override async Task<WeatherReading> GetWeatherAsync(City city, CancellationToken cancellationToken)
    {
        var key = options.Value.OpenWeather.ApiKey;
        RequireKey(key);
        var url = FormattableString.Invariant(
            $"data/2.5/weather?lat={city.Latitude}&lon={city.Longitude}&units=metric&appid={Uri.EscapeDataString(key)}");
        var data = await GetJsonAsync<OpenWeatherResponse>(url, cancellationToken);
        // OpenWeather's metric wind speed is m/s; our contract uses km/h.
        return Reading(city, data.Main?.Temp, data.Main?.Humidity, data.Wind?.Speed * 3.6, data.Dt);
    }

    private sealed record OpenWeatherResponse(Measurements? Main, WindData? Wind, long? Dt);
    private sealed record Measurements(double? Temp, int? Humidity);
    private sealed record WindData([property: JsonPropertyName("speed")] double? Speed);
}
