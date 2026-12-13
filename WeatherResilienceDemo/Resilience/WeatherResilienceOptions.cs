using System.ComponentModel.DataAnnotations;

namespace WeatherResilienceDemo.Resilience;

public sealed class WeatherResilienceOptions
{
    [Range(0, 5)] public int MaxRetryAttempts { get; set; } = 2;
    [Range(0, 5000)] public int RetryDelayMilliseconds { get; set; } = 250;
    public bool UseJitter { get; set; } = true;
    [Range(0.01, 60)] public double AttemptTimeoutSeconds { get; set; } = 2;
    [Range(0.01, 120)] public double TotalTimeoutSeconds { get; set; } = 20;
    [Range(0.01, 1)] public double CircuitFailureRatio { get; set; } = 1;
    [Range(2, 1000)] public int CircuitMinimumThroughput { get; set; } = 3;
    [Range(0.5, 120)] public double CircuitSamplingSeconds { get; set; } = 30;
    [Range(0.01, 120)] public double CircuitBreakSeconds { get; set; } = 10;
}
