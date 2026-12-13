using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using WeatherResilienceDemo.Domain;
using WeatherResilienceDemo.Providers;
using WeatherResilienceDemo.Resilience;

namespace WeatherResilienceDemo.Controllers;

[ApiController]
[Route("api/demo")]
public sealed class DemoController(IWebHostEnvironment environment, CircuitRegistry circuits,
    IOptions<WeatherProviderOptions> credentials, IOptions<WeatherResilienceOptions> resilience) : ControllerBase
{
    [HttpGet("state")]
    public IActionResult GetState()
    {
        if (!environment.IsDevelopment())
        {
            return NotFound();
        }

        return new JsonResult(new
        {
            users = DemoCatalog.Users,
            circuits = circuits.Snapshot(),
            credentials = new
            {
                openWeatherConfigured = !string.IsNullOrWhiteSpace(credentials.Value.OpenWeather.ApiKey),
                weatherApiConfigured = !string.IsNullOrWhiteSpace(credentials.Value.WeatherApi.ApiKey)
            },
            resilience = resilience.Value
        });
    }
}
