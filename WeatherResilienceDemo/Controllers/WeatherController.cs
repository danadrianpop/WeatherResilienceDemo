using Microsoft.AspNetCore.Mvc;
using WeatherResilienceDemo.Domain;
using WeatherResilienceDemo.Services;

namespace WeatherResilienceDemo.Controllers;

[ApiController]
[Route("api")]
public sealed class WeatherController(WeatherService weatherService, IWebHostEnvironment environment) : ControllerBase
{
    [HttpGet("cities")]
    public JsonResult GetCities() => new(DemoCatalog.Cities);

    [HttpGet("weather")]
    public async Task<IActionResult> GetWeatherAsync()
    {
        var isDevelopment = environment.IsDevelopment();
        var parameters = Request.Query;
        var cityId = parameters["city"].FirstOrDefault() ?? "bucharest";
        var userId = parameters["user"].FirstOrDefault() ?? (isDevelopment ? "ana" : "visitor");
        var modeText = parameters["mode"].FirstOrDefault() ?? (isDevelopment ? "simulated" : "live");
        var scenarioText = parameters["scenario"].FirstOrDefault() ?? "healthy";
        var resilienceText = parameters["resilience"].FirstOrDefault() ?? "true";
        var city = DemoCatalog.Cities.FirstOrDefault(x => x.Id == cityId);
        var user = DemoCatalog.Users.FirstOrDefault(x => x.Id == userId);

        if (city is null || user is null
            || !Enum.TryParse<WeatherMode>(modeText, true, out var mode) || !Enum.IsDefined(mode)
            || !Enum.TryParse<DemoScenario>(scenarioText, true, out var scenario) || !Enum.IsDefined(scenario)
            || !bool.TryParse(resilienceText, out var resilience))
        {
            return Problem(statusCode: 400, title: "Invalid parameters",
                detail: "Choose a city, user, mode and scenario from the available options.");
        }

        if ((mode == WeatherMode.Live && scenario != DemoScenario.Healthy)
            || (!isDevelopment && (mode != WeatherMode.Live
                || scenario != DemoScenario.Healthy || !resilience || user.Id != "visitor")))
        {
            return Problem(statusCode: 400, title: "Scenario unavailable",
                detail: "Simulation, demo identities and the comparison without Polly are only available in Development. Live mode uses the Healthy scenario.");
        }

        var result = await weatherService.GetAsync(new(city, user, mode, scenario, resilience),
            HttpContext.TraceIdentifier, HttpContext.RequestAborted);
        return new JsonResult(result.Response) { StatusCode = result.StatusCode };
    }
}
