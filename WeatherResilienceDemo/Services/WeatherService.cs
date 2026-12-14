using Microsoft.FeatureManagement;
using Polly;
using Polly.CircuitBreaker;
using Polly.Registry;
using Polly.Timeout;
using WeatherResilienceDemo.Domain;
using WeatherResilienceDemo.Providers;
using WeatherResilienceDemo.Resilience;

namespace WeatherResilienceDemo.Services;

public sealed class WeatherService(IVariantFeatureManagerSnapshot featureManager,
    ResiliencePipelineProvider<string> pipelines, CircuitRegistry circuits,
    OpenWeatherClient openWeather, WeatherApiClient weatherApi,
    SimulatedWeatherProvider simulator, ILogger<WeatherService> logger)
{
    public async Task<WeatherExecutionResult> GetAsync(WeatherQuery query, string requestId, CancellationToken cancellationToken)
    {
        // Percentage must not choose a different provider during a retry.
        var features = new FeatureDecisions(await featureManager.IsEnabledAsync("NewProviderV2"),
            await featureManager.IsEnabledAsync("EnableFallbackProvider"));
        var selected = features.NewProviderV2 
            ? WeatherProviderId.WeatherApi 
            : WeatherProviderId.OpenWeather;
        var execution = new WeatherExecution(query, features, requestId);
        execution.Add("FeatureManagement", "selection", $"Selected provider: {selected}. This decision remains unchanged for the current request.");
        execution.FallbackAction = token => ExecuteProviderAsync(WeatherProviderId.OpenWeather, execution, token);

        WeatherReading? weather = null;
        string? error = null;
        var status = StatusCodes.Status200OK;
        try
        {
            weather = query.Resilience
                ? await ExecuteOverallAsync(selected, execution, cancellationToken)
                : await CallProviderAsync(selected, execution, cancellationToken);
            execution.Add(weather.Provider.ToString(), "completed", "Weather data retrieved successfully.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw; // User cancellation is not an upstream outage.
        }
        catch (TimeoutRejectedException)
        {
            status = StatusCodes.Status504GatewayTimeout;
            error = "Weather data was not received within the available time.";
        }
        catch (WeatherProviderException exception)
        {
            status = StatusCodes.Status503ServiceUnavailable;
            error = exception.Message;
        }
        catch (BrokenCircuitException)
        {
            status = StatusCodes.Status503ServiceUnavailable;
            error = "The provider circuit is open. Try again after the recovery period.";
        }

        if (error is not null) execution.Add("Application", "failed", error);
        var diagnostics = execution.Diagnostics(selected, weather?.Provider, circuits.Snapshot());
        logger.LogInformation("Weather request {RequestId}: {Mode}, {SelectedProvider} -> {FinalProvider}, HTTP {StatusCode}, {DurationMs} ms",
            requestId, query.Mode, selected, weather?.Provider, status, diagnostics.DurationMs);
        return new(status, new(weather, error, diagnostics));
    }

    private async ValueTask<WeatherReading> ExecuteOverallAsync(WeatherProviderId selected,
        WeatherExecution execution, CancellationToken cancellationToken)
    {
        var context = ResilienceContextPool.Shared.Get(cancellationToken);
        context.Properties.Set(WeatherPipelines.ExecutionKey, execution);
        try
        {
            return await pipelines.GetPipeline<WeatherReading>(WeatherPipelines.OverallKey)
                .ExecuteAsync(ctx => ExecuteProviderAsync(selected, execution, ctx.CancellationToken), context);
        }
        finally { ResilienceContextPool.Shared.Return(context); }
    }

    private async ValueTask<WeatherReading> ExecuteProviderAsync(WeatherProviderId provider,
        WeatherExecution execution, CancellationToken cancellationToken)
    {
        var context = ResilienceContextPool.Shared.Get(cancellationToken);
        context.Properties.Set(WeatherPipelines.ExecutionKey, execution);
        try
        {
            return await pipelines.GetPipeline<WeatherReading>(CircuitRegistry.Key(provider, execution.Query.Mode))
                .ExecuteAsync(async ctx => await CallProviderAsync(provider, execution, ctx.CancellationToken), context);
        }
        finally { ResilienceContextPool.Shared.Return(context); }
    }

    private async Task<WeatherReading> CallProviderAsync(WeatherProviderId provider,
        WeatherExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var attempt = execution.NextAttempt(provider);
        execution.Add(provider.ToString(), "attempt", $"Attempt {attempt} to {provider} ({execution.Query.Mode}).");
        try
        {
            var result = execution.Query.Mode == WeatherMode.Simulated
                ? await simulator.GetWeatherAsync(provider, execution, attempt, cancellationToken)
                : await (provider == WeatherProviderId.OpenWeather ? (IWeatherProvider)openWeather : weatherApi)
                    .GetWeatherAsync(execution.Query.City, cancellationToken);
            execution.Add(provider.ToString(), "success", "The provider responded successfully.");
            return result;
        }
        catch (WeatherProviderException exception)
        {
            execution.Add(provider.ToString(), "providerError", exception.Message);
            throw;
        }
    }
}
