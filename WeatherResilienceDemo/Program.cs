using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.FeatureManagement;
using WeatherResilienceDemo.Features;
using WeatherResilienceDemo.Providers;
using WeatherResilienceDemo.Resilience;
using WeatherResilienceDemo.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("featureflags.json", optional: false, reloadOnChange: true)
    .AddJsonFile("resilience.json", optional: false, reloadOnChange: false);

builder.Services.AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

builder.Services.AddProblemDetails();
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddHttpContextAccessor();
builder.Services.AddFeatureManagement().WithTargeting<DemoTargetingContextAccessor>();
builder.Services.Configure<ConfigurationFeatureDefinitionProviderOptions>(options => options.CustomConfigurationMergingEnabled = true);
builder.Services.Configure<WeatherProviderOptions>(builder.Configuration.GetSection("WeatherProviders"));
builder.Services.AddOptions<WeatherResilienceOptions>()
    .Bind(builder.Configuration.GetSection("Resilience")).ValidateDataAnnotations().ValidateOnStart();

builder.Services.AddHttpClient<OpenWeatherClient>(client =>
{
    client.BaseAddress = new Uri("https://api.openweathermap.org/");
    client.Timeout = Timeout.InfiniteTimeSpan;
});
builder.Services.AddHttpClient<WeatherApiClient>(client =>
{
    client.BaseAddress = new Uri("https://api.weatherapi.com/");
    client.Timeout = Timeout.InfiniteTimeSpan;
});
// Both APIs put keys in query strings. Log only our sanitized diagnostics.
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.None);
builder.Services.AddSingleton<SimulatedWeatherProvider>();
builder.Services.AddScoped<WeatherService>();
WeatherPipelines.Register(builder.Services);

var app = builder.Build();
app.UseExceptionHandler();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapControllers();
app.Run();

// Allows integration tests to host the actual application in memory.
public partial class Program;
