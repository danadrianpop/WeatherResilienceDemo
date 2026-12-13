using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using WeatherResilienceDemo.Domain;
using WeatherResilienceDemo.Providers;
using WeatherResilienceDemo.Resilience;

namespace WeatherResilienceDemo.Tests;

internal sealed class TestApplication : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings;
    private readonly string? _featureFile;
    private readonly string _environment;
    private readonly Action<WeatherResilienceOptions>? _configure;
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero));
    public MemoryLogger Logs { get; } = new();
    public StubHandler WeatherApiHandler { get; } = new();
    public StubHandler OpenWeatherHandler { get; } = new();
    public bool ConfigureCredentials { get; set; }
    public IConfigurationRoot? Configuration { get; private set; }
    public const string SecretMarker = "test-secret-never-in-output";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

    public TestApplication(bool useNewProvider = true, bool fallback = true,
        string filter = "", int percentage = 0, string? featureFile = null,
        string environment = "Development", Action<WeatherResilienceOptions>? configure = null)
    {
        _featureFile = featureFile;
        _environment = environment;
        _configure = configure;
        const string prefix = "feature_management:feature_flags:";
        _settings = new()
        {
            [$"{prefix}0:id"] = "NewProviderV2",
            [$"{prefix}0:enabled"] = useNewProvider.ToString(),
            [$"{prefix}0:conditions:client_filters:0:name"] = filter.Length > 0 ? filter : "Microsoft.Percentage",
            [$"{prefix}0:conditions:client_filters:0:parameters:Value"] = (filter.Length > 0 ? percentage : 100).ToString(),
            [$"{prefix}0:conditions:client_filters:0:parameters:Audience:Groups:0:Name"] = "BetaTesters",
            [$"{prefix}0:conditions:client_filters:0:parameters:Audience:Groups:0:RolloutPercentage"] = "100",
            [$"{prefix}0:conditions:client_filters:0:parameters:Audience:DefaultRolloutPercentage"] = percentage.ToString(),
            [$"{prefix}1:id"] = "EnableFallbackProvider",
            [$"{prefix}1:enabled"] = fallback.ToString()
        };
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        builder.UseContentRoot(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../WeatherResilienceDemo")));
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(_settings);
            if (_featureFile is not null) configuration.AddJsonFile(_featureFile, optional: false, reloadOnChange: true);
        });
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.PostConfigure<WeatherResilienceOptions>(options =>
            {
                options.RetryDelayMilliseconds = 1;
                options.UseJitter = false;
                options.AttemptTimeoutSeconds = 0.5;
                options.TotalTimeoutSeconds = 5;
                _configure?.Invoke(options);
            });
            services.PostConfigure<WeatherProviderOptions>(options =>
            {
                options.OpenWeather.ApiKey = ConfigureCredentials ? SecretMarker : "";
                options.WeatherApi.ApiKey = ConfigureCredentials ? SecretMarker : "";
            });
            services.AddHttpClient<WeatherApiClient>().ConfigurePrimaryHttpMessageHandler(() => WeatherApiHandler);
            services.AddHttpClient<OpenWeatherClient>().ConfigurePrimaryHttpMessageHandler(() => OpenWeatherHandler);
        });
    }

    public HttpClient Client()
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost"), AllowAutoRedirect = false });
        Configuration = (IConfigurationRoot)Services.GetRequiredService<IConfiguration>();
        return client;
    }

    public async Task<T> CompleteAsync<T>(Task<T> task)
    {
        for (var i = 0; i < 2000 && !task.IsCompleted; i++)
        {
            Clock.Advance(TimeSpan.FromMilliseconds(20));
            await Task.Delay(1);
        }
        return await task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    public async Task<(HttpResponseMessage Http, WeatherResponse Data)> QueryAsync(HttpClient client,
        string query = "", CancellationToken cancellationToken = default)
    {
        var response = await CompleteAsync(client.GetAsync($"/api/weather?city=bucharest&user=ana&mode=simulated&{query}", cancellationToken));
        var data = JsonSerializer.Deserialize<WeatherResponse>(await response.Content.ReadAsStringAsync(cancellationToken), Json)!;
        return (response, data);
    }
}

internal sealed class StubHandler : HttpMessageHandler
{
    private int _calls;
    public int Calls => _calls;
    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Respond { get; set; } =
        (_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        return Respond(request, cancellationToken);
    }
}

internal sealed class MemoryLogger : ILoggerProvider
{
    public ConcurrentQueue<string> Messages { get; } = new();
    public ILogger CreateLogger(string categoryName) => new Sink(Messages);
    public void Dispose() { }
    private sealed class Sink(ConcurrentQueue<string> messages) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => messages.Enqueue(formatter(state, exception));
    }
}
