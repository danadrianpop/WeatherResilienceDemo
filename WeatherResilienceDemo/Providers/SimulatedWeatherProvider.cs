using WeatherResilienceDemo.Domain;

namespace WeatherResilienceDemo.Providers;

public sealed class SimulatedWeatherProvider(TimeProvider timeProvider)
{
    public async Task<WeatherReading> GetWeatherAsync(WeatherProviderId provider,
        WeatherExecution execution, int attempt, CancellationToken cancellationToken)
    {
        var scenario = execution.Query.Scenario;
        var isNewProvider = provider == WeatherProviderId.WeatherApi;
        if (scenario == DemoScenario.BothUnavailable
            || (isNewProvider && (scenario == DemoScenario.Unavailable
                || (scenario == DemoScenario.Transient && attempt <= 2))))
            throw new WeatherProviderException(provider, ProviderFailureKind.Transient,
                $"{provider}: simulated HTTP 503.", 503);

        var delay = isNewProvider && scenario == DemoScenario.Slow
            ? TimeSpan.FromSeconds(3) : TimeSpan.FromMilliseconds(60);
        await Task.Delay(delay, timeProvider, cancellationToken);

        var temperature = execution.Query.City.Id switch
        {
            "cluj" => 7.2,
            "iasi" => 8.4,
            _ => 10.6
        };
        return new(execution.Query.City.Name, temperature + (isNewProvider ? 0.4 : 0),
            isNewProvider ? 68 : 70, isNewProvider ? 12.6 : 11.9,
            timeProvider.GetUtcNow(), provider);
    }
}
