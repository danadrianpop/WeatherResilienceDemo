using System.Collections.Concurrent;
using System.Diagnostics;

namespace WeatherResilienceDemo.Domain;

public enum WeatherProviderId { OpenWeather, WeatherApi }
public enum WeatherMode { Simulated, Live }
public enum DemoScenario { Healthy, Transient, Slow, Unavailable, BothUnavailable }
public enum ProviderFailureKind { Transient, Configuration, InvalidData }

public sealed record City(string Id, string Name, double Latitude, double Longitude);
public sealed record DemoUser(string Id, string Name, string[] Groups);
public sealed record WeatherQuery(City City, DemoUser User, WeatherMode Mode, DemoScenario Scenario, bool Resilience);
public sealed record WeatherReading(string City, double TemperatureC, int HumidityPercent,
    double WindSpeedKph, DateTimeOffset ObservedAtUtc, WeatherProviderId Provider);
public sealed record FeatureDecisions(bool NewProviderV2, bool EnableFallbackProvider);
public sealed record DemoEvent(DateTimeOffset AtUtc, double ElapsedMs, string Provider,
    string Type, string Message);
public sealed record CircuitSnapshot(WeatherProviderId Provider, WeatherMode Mode, string State);
public sealed record WeatherDiagnostics(string RequestId, WeatherMode Mode, DemoScenario Scenario,
    bool Resilience, string User, FeatureDecisions Features, WeatherProviderId SelectedProvider,
    WeatherProviderId? FinalProvider, bool FallbackUsed, double DurationMs,
    IReadOnlyDictionary<string, int> Attempts, IReadOnlyList<DemoEvent> Events,
    IReadOnlyList<CircuitSnapshot> Circuits);
public sealed record WeatherResponse(WeatherReading? Weather, string? Error, WeatherDiagnostics Diagnostics);
public sealed record WeatherExecutionResult(int StatusCode, WeatherResponse Response);

public static class DemoCatalog
{
    public static readonly IReadOnlyList<City> Cities =
    [
        new("bucharest", "Bucharest", 44.4268, 26.1025),
        new("cluj", "Cluj-Napoca", 46.7712, 23.6236),
        new("iasi", "Iasi", 47.1585, 27.6014)
    ];

    // These identities are a demonstration, not authentication or authorization.
    public static readonly IReadOnlyList<DemoUser> Users =
    [
        new("ana", "Ana — BetaTesters", ["BetaTesters"]),
        new("visitor", "Visitor", [])
    ];
}

public sealed class WeatherProviderException : Exception
{
    public WeatherProviderException(WeatherProviderId provider, ProviderFailureKind kind,
        string message, int? statusCode = null, TimeSpan? retryAfter = null) : base(message)
    {
        Provider = provider;
        Kind = kind;
        StatusCode = statusCode;
        RetryAfter = retryAfter;
    }

    public WeatherProviderId Provider { get; }
    public ProviderFailureKind Kind { get; }
    public int? StatusCode { get; }
    public TimeSpan? RetryAfter { get; }
}

// All mutable execution data belongs to a single incoming request.
public sealed class WeatherExecution(WeatherQuery query, FeatureDecisions features, string requestId)
{
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly ConcurrentQueue<DemoEvent> _events = new();
    private readonly ConcurrentDictionary<string, int> _attempts = new();

    public WeatherQuery Query { get; } = query;
    public FeatureDecisions Features { get; } = features;
    public string RequestId { get; } = requestId;
    public bool FallbackUsed { get; set; }
    public Func<CancellationToken, ValueTask<WeatherReading>>? FallbackAction { get; set; }

    public int NextAttempt(WeatherProviderId provider) =>
        _attempts.AddOrUpdate(provider.ToString(), 1, static (_, value) => value + 1);

    public void Add(string provider, string type, string message) =>
        _events.Enqueue(new(DateTimeOffset.UtcNow, Math.Round(_watch.Elapsed.TotalMilliseconds, 1),
            provider, type, message));

    public WeatherDiagnostics Diagnostics(WeatherProviderId selected, WeatherProviderId? final,
        IReadOnlyList<CircuitSnapshot> circuits) => new(RequestId, Query.Mode, Query.Scenario,
            Query.Resilience, Query.User.Id, Features, selected, final, FallbackUsed,
            Math.Round(_watch.Elapsed.TotalMilliseconds, 1), new Dictionary<string, int>(_attempts),
            _events.ToArray(), circuits);
}
