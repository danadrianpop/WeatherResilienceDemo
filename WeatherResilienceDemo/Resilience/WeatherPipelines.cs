using Microsoft.Extensions.Options;
using Polly;
using Polly.CircuitBreaker;
using Polly.Fallback;
using Polly.Retry;
using Polly.Timeout;
using WeatherResilienceDemo.Domain;

namespace WeatherResilienceDemo.Resilience;

public static class WeatherPipelines
{
    public const string OverallKey = "weather-overall";
    public static readonly ResiliencePropertyKey<WeatherExecution> ExecutionKey = new("weather-execution");
    public static bool IsTransient(Exception? exception) => exception is
        WeatherProviderException { Kind: ProviderFailureKind.Transient } or TimeoutRejectedException;
    private static bool CanFallback(Exception? exception) => IsTransient(exception) || exception is BrokenCircuitException;

    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<CircuitRegistry>();
        services.AddResiliencePipeline<string, WeatherReading>(OverallKey, (builder, context) =>
        {
            var options = context.ServiceProvider.GetRequiredService<IOptions<WeatherResilienceOptions>>().Value;
            builder.TimeProvider = context.ServiceProvider.GetRequiredService<TimeProvider>();
            builder.AddTimeout(new TimeoutStrategyOptions
            {
                Timeout = TimeSpan.FromSeconds(options.TotalTimeoutSeconds),
                OnTimeout = args =>
                {
                    Event(args.Context, "Total", "totalTimeout", "The total request time budget was exceeded.");
                    return default;
                }
            });
        });

        foreach (var provider in Enum.GetValues<WeatherProviderId>())
        foreach (var mode in Enum.GetValues<WeatherMode>())
        {
            services.AddResiliencePipeline<string, WeatherReading>(CircuitRegistry.Key(provider, mode), (builder, context) =>
            {
                var options = context.ServiceProvider.GetRequiredService<IOptions<WeatherResilienceOptions>>().Value;
                var states = context.ServiceProvider.GetRequiredService<CircuitRegistry>();
                builder.TimeProvider = context.ServiceProvider.GetRequiredService<TimeProvider>();

                // Outside B's breaker: successful fallback does not count as a success of B.
                if (provider == WeatherProviderId.WeatherApi)
                {
                    builder.AddFallback(new FallbackStrategyOptions<WeatherReading>
                    {
                        ShouldHandle = args => new ValueTask<bool>(
                            args.Context.Properties.GetValue(ExecutionKey, null!) is { } execution
                            && execution.Features.EnableFallbackProvider && CanFallback(args.Outcome.Exception)),
                        OnFallback = args =>
                        {
                            var execution = args.Context.Properties.GetValue(ExecutionKey, null!);
                            execution.FallbackUsed = true;
                            execution.Add(provider.ToString(), "fallback", "The operation against B failed. Trying OpenWeather (A).");
                            return default;
                        },
                        FallbackAction = async args =>
                        {
                            var execution = args.Context.Properties.GetValue(ExecutionKey, null!);
                            return Outcome.FromResult(await execution.FallbackAction!(args.Context.CancellationToken));
                        }
                    });
                }

                // Count completed logical operations, not individual retry attempts.
                builder.AddCircuitBreaker(new CircuitBreakerStrategyOptions<WeatherReading>
                {
                    ShouldHandle = args => new ValueTask<bool>(IsTransient(args.Outcome.Exception)),
                    FailureRatio = options.CircuitFailureRatio,
                    MinimumThroughput = options.CircuitMinimumThroughput,
                    SamplingDuration = TimeSpan.FromSeconds(options.CircuitSamplingSeconds),
                    BreakDuration = TimeSpan.FromSeconds(options.CircuitBreakSeconds),
                    StateProvider = states.Get(provider, mode),
                    OnOpened = args =>
                    {
                        Event(args.Context, provider.ToString(), "circuitOpened", "Circuit opened. Subsequent calls are temporarily rejected.");
                        return default;
                    },
                    OnHalfOpened = args =>
                    {
                        Event(args.Context, provider.ToString(), "circuitHalfOpen", "Circuit HalfOpen: allowing a recovery probe.");
                        return default;
                    },
                    OnClosed = args =>
                    {
                        Event(args.Context, provider.ToString(), "circuitClosed", "The recovery probe succeeded. Circuit closed.");
                        return default;
                    }
                });

                builder.AddRetry(new RetryStrategyOptions<WeatherReading>
                {
                    ShouldHandle = args => new ValueTask<bool>(IsTransient(args.Outcome.Exception)),
                    MaxRetryAttempts = options.MaxRetryAttempts,
                    Delay = TimeSpan.FromMilliseconds(options.RetryDelayMilliseconds),
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = options.UseJitter,
                    DelayGenerator = args => new ValueTask<TimeSpan?>(
                        (args.Outcome.Exception as WeatherProviderException)?.RetryAfter),
                    OnRetry = args =>
                    {
                        Event(args.Context, provider.ToString(), "retry",
                            $"Retry {args.AttemptNumber + 1}, after {args.RetryDelay.TotalMilliseconds:0} ms.");
                        return default;
                    }
                });

                builder.AddTimeout(new TimeoutStrategyOptions
                {
                    Timeout = TimeSpan.FromSeconds(options.AttemptTimeoutSeconds),
                    OnTimeout = args =>
                    {
                        Event(args.Context, provider.ToString(), "timeout", "The attempt exceeded the configured timeout.");
                        return default;
                    }
                });
            });
        }
    }

    private static void Event(ResilienceContext context, string provider, string type, string message)
    {
        if (context.Properties.TryGetValue(ExecutionKey, out var execution))
            execution.Add(provider, type, message);
    }
}
