using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Microsoft.FeatureManagement;
using WeatherResilienceDemo.Domain;
using WeatherResilienceDemo.Features;
using WeatherResilienceDemo.Providers;
using WeatherResilienceDemo.Resilience;
using WeatherResilienceDemo.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("featureflags.json", optional: false, reloadOnChange: true)
    .AddJsonFile("resilience.json", optional: false, reloadOnChange: false);

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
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

app.MapGet("/api/cities", () => DemoCatalog.Cities);
app.MapGet("/api/weather", async (HttpContext context, WeatherService weatherService) =>
{
    var parameters = context.Request.Query;
    var cityId = parameters["city"].FirstOrDefault() ?? "bucharest";
    var userId = parameters["user"].FirstOrDefault() ?? (app.Environment.IsDevelopment() ? "ana" : "visitor");
    var modeText = parameters["mode"].FirstOrDefault() ?? (app.Environment.IsDevelopment() ? "simulated" : "live");
    var scenarioText = parameters["scenario"].FirstOrDefault() ?? "healthy";
    var resilienceText = parameters["resilience"].FirstOrDefault() ?? "true";
    var city = DemoCatalog.Cities.FirstOrDefault(x => x.Id == cityId);
    var user = DemoCatalog.Users.FirstOrDefault(x => x.Id == userId);

    if (city is null || user is null
        || !Enum.TryParse<WeatherMode>(modeText, true, out var mode) || !Enum.IsDefined(mode)
        || !Enum.TryParse<DemoScenario>(scenarioText, true, out var scenario) || !Enum.IsDefined(scenario)
        || !bool.TryParse(resilienceText, out var resilience))
        return Results.Problem(statusCode: 400, title: "Invalid parameters",
            detail: "Choose a city, user, mode and scenario from the available options.");

    if ((mode == WeatherMode.Live && scenario != DemoScenario.Healthy)
        || (!app.Environment.IsDevelopment() && (mode != WeatherMode.Live
            || scenario != DemoScenario.Healthy || !resilience || user.Id != "visitor")))
        return Results.Problem(statusCode: 400, title: "Scenario unavailable",
            detail: "Simulation, demo identities and the comparison without Polly are only available in Development. Live mode uses the Healthy scenario.");

    var result = await weatherService.GetAsync(new(city, user, mode, scenario, resilience),
        context.TraceIdentifier, context.RequestAborted);
    return Results.Json(result.Response, statusCode: result.StatusCode);
});

if (app.Environment.IsDevelopment())
{
    app.MapGet("/api/demo/state", (CircuitRegistry circuits, IOptions<WeatherProviderOptions> credentials,
        IOptions<WeatherResilienceOptions> resilience) => Results.Ok(new
    {
        users = DemoCatalog.Users,
        circuits = circuits.Snapshot(),
        credentials = new
        {
            openWeatherConfigured = !string.IsNullOrWhiteSpace(credentials.Value.OpenWeather.ApiKey),
            weatherApiConfigured = !string.IsNullOrWhiteSpace(credentials.Value.WeatherApi.ApiKey)
        },
        resilience = resilience.Value
    }));
}

app.Run();

// Allows integration tests to host the actual application in memory.
public partial class Program;
