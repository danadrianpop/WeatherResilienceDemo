using WeatherResilienceDemo.Domain;

namespace WeatherResilienceDemo.Providers;

public interface IWeatherProvider
{
    WeatherProviderId Id { get; }
    Task<WeatherReading> GetWeatherAsync(City city, CancellationToken cancellationToken);
}

public sealed class WeatherProviderOptions
{
    public ProviderCredentials OpenWeather { get; set; } = new();
    public ProviderCredentials WeatherApi { get; set; } = new();
}

public sealed class ProviderCredentials
{
    public string ApiKey { get; set; } = "";
}
