using Polly.CircuitBreaker;
using WeatherResilienceDemo.Domain;

namespace WeatherResilienceDemo.Resilience;

public sealed class CircuitRegistry
{
    private readonly Dictionary<string, CircuitBreakerStateProvider> _states = new();

    public CircuitRegistry()
    {
        foreach (var provider in Enum.GetValues<WeatherProviderId>())
        foreach (var mode in Enum.GetValues<WeatherMode>())
            _states.Add(Key(provider, mode), new CircuitBreakerStateProvider());
    }

    public static string Key(WeatherProviderId provider, WeatherMode mode) => $"{provider}/{mode}";
    public CircuitBreakerStateProvider Get(WeatherProviderId provider, WeatherMode mode) => _states[Key(provider, mode)];
    public IReadOnlyList<CircuitSnapshot> Snapshot() =>
        (from provider in Enum.GetValues<WeatherProviderId>()
         from mode in Enum.GetValues<WeatherMode>()
         select new CircuitSnapshot(provider, mode, Get(provider, mode).CircuitState.ToString())).ToArray();
}
