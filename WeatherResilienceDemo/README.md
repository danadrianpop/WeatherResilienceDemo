# Weather Lab — Polly and Microsoft Feature Management

Local proof of concept for gradually rolling out a new weather provider and handling dependency failures. A single ASP.NET Core Web API project targeting .NET 11 serves the controller routes and the HTML/CSS/JavaScript frontend.

- **A — OpenWeather**: the original and fallback provider.
- **B — WeatherAPI.com**: the new integration.
- **Feature Management** selects the provider and enables or disables fallback.
- **Polly** handles Retry, Timeout, Circuit Breaker and Fallback.

## Getting started

Open `WeatherResilienceDemo.slnx` in Visual Studio 2026 Community, set the web project as the Startup Project and press F5. The ASP.NET and web development workload is required.

Alternatively, run these commands from the application directory:

```powershell
dotnet restore WeatherResilienceDemo.slnx
dotnet run --no-launch-profile --urls http://localhost:5080 -- --environment Development
```

Open [http://localhost:5080](http://localhost:5080). **Simulated** mode works without API keys or an internet connection. Restoring packages requires internet access on the first run.

## API keys for Live mode

Right-click the web project → **Manage User Secrets** and configure:

```json
{
  "WeatherProviders": {
    "OpenWeather": { "ApiKey": "YOUR_OPENWEATHER_KEY" },
    "WeatherApi": { "ApiKey": "YOUR_WEATHERAPI_KEY" }
  }
}
```

User Secrets is a local development mechanism, not an encrypted vault. The file is stored outside the project and is not committed to Git. The UI only reports whether keys are configured. Restart the application after changing the keys: they use `IOptions`, unlike feature flags that are reloaded from JSON.

Live mode retrieves current weather through HTTPS calls from the backend. OpenWeather uses `data/2.5/weather`; WeatherAPI.com uses `v1/current.json`. An OpenWeather One Call subscription is not required. Invalid or inactive keys produce an explanatory error without retry or fallback. Keys are not included in HTML, diagnostics, HTTP logs or error messages.

## Your first experiment

1. Select **Ana — BetaTesters**, **Simulated**, **Everything works**, with Polly enabled.
2. Run the experiment: Targeting selects B, which succeeds on the first attempt.
3. Select **B: two failures, then success**: two retries, three attempts and no fallback.
4. Disable **Polly protection** and repeat: a single attempt returns HTTP 503.
5. Enable Polly again and try **B: slow response**: each attempt times out, then A responds.

Simulated data is explicitly labelled. The Transient, Slow and Unavailable scenarios only affect B; BothUnavailable affects both A and B. Simulation does not generate external traffic.

## Feature flags without restarting

The active configuration is `featureflags.json`, using the `feature_management` schema. Save your change and run a new request after the file watcher detects it, usually within a second.

| Flag | false | true |
| --- | --- | --- |
| NewProviderV2 | Select A | Select B if the configured filters allow it |
| EnableFallbackProvider | No fallback provider for B | B can call A after an eligible failure |

Complete examples are provided in `examples/flags-boolean.json`, `examples/flags-percentage.json` and `examples/flags-targeting.json`. Copy an example into the active file. Only `featureflags.json` is watched for changes.

```powershell
Copy-Item -LiteralPath examples/flags-percentage.json -Destination featureflags.json
```

- **Boolean:** change `enabled` to switch the feature on or off globally.
- **Percentage:** approximately 10% of evaluations select B, not exactly two out of 20. The batch button is only available in Simulated mode and counts the selected provider rather than the final provider.
- **Targeting:** Ana belongs to BetaTesters, with a 100% rollout. Visitor participates in the default 10% rollout, with consistent selection based on identity. Repeated requests from the same user do not reproduce the Percentage distribution.

Targeting is the default. Percentage and Targeting are demonstrated separately. Flags are evaluated once per request; retries and fallback do not reevaluate the provider selection. Changing a flag does not interrupt an in-flight request.

## Polly strategy order

```text
Total timeout (20 s)
└─ selected provider
   ├─ A: Circuit Breaker → Retry → Per-attempt timeout → call A
   └─ B: Fallback
         ├─ Circuit Breaker → Retry → Per-attempt timeout → call B
         └─ if allowed and B fails: execute A's pipeline
```

The settings in `resilience.json` are applied at startup. Demo values: at most two retries, exponential backoff starting at 250 ms with jitter, a two-second per-attempt timeout and a total budget of 20 seconds. The circuit requires at least three logical operations and a 100% failure ratio within 30 seconds, with a ten-second break.

The circuit breaker wraps retry, so it counts the operation's failure after retries are exhausted. Fallback wraps B's circuit breaker, so A's success does not improve B's failure statistics. There are four independent circuits: A/B × Live/Simulated. Pipelines are reused between requests, including when a flag changes.

**To demonstrate the circuit breaker**, restart the application, then run three Unavailable requests for Ana with Polly enabled. The next request skips B and goes directly to A. After ten seconds, select Healthy and run again to see HalfOpen and Closed. Successes within the previous 30 seconds can prevent the 100% threshold from being reached, so this demonstration starts with a fresh process. Refreshing the state does not itself execute a recovery probe.

Connection errors, Polly timeouts and HTTP 408/429/500/502/503/504 are eligible for retry and fallback. `Retry-After` is respected within the total budget. Invalid data, authentication/configuration errors and user cancellation are not retried. Without Polly, a single call is made without fallback. This comparison is only available in Development.

## API

`WeatherController` handles weather requests and the city catalogue. `DemoController` checks the hosting environment before serving demo state. The controllers handle HTTP requests and responses, while `WeatherService` evaluates feature flags and runs the Polly pipelines.

```http
GET /api/cities
GET /api/weather?city=bucharest&user=ana&mode=simulated&scenario=transient&resilience=true
GET /api/demo/state
```

Cities: `bucharest`, `cluj`, `iasi`. Demo users: `ana`, `visitor`. Modes: `simulated`, `live`. Scenarios: `healthy`, `transient`, `slow`, `unavailable`, `bothUnavailable`. Live mode only accepts Healthy.

The response contains `weather`, `error` and `diagnostics`. Diagnostics show the selection, final provider, flags, elapsed time, attempts, circuits and request events. HTTP 400 indicates invalid input; 503 indicates unavailability or invalid Live configuration; 504 indicates a timeout without a successful fallback. No fabricated weather data is returned if both providers fail.

`GET /api/demo/state` returns demo data in Development and HTTP 404 in every other environment. The route is registered in all environments. Simulation, demo users and disabling Polly are only available in Development. The application is intended for local use. Demo identities are not authentication. Other environments use Live mode, Polly enabled and the `visitor` user.

## Rebuilds and locked files

Stop the application before rebuilding: press **Shift+F5** if it was started in Visual Studio, or **Ctrl+C** in the terminal running `dotnet run`. Closing the browser page does not stop the server.

If MSB3027/MSB3021 reports that another process is using `WeatherResilienceDemo.exe`, stop the instance identified in the error and run Rebuild Solution again. CS0006 in the test project can be a secondary error because the web project could not produce the required assembly. Project references do not need to be changed for this issue.

## Tests

```powershell
dotnet test WeatherResilienceDemo.slnx
```

Tests run offline using WebApplicationFactory, controlled HTTP responses and FakeTimeProvider. They cover mapping, feature flag selection, JSON reload, retry, Retry-After, timeouts, circuit breaking and recovery, fallback, concurrency, cancellation, secret redaction and Production restrictions. No test calls a real provider.

## Recommended study order

1. `Controllers` defines the HTTP routes and request handling.
2. `Providers` integrates the external APIs and normalises their data.
3. `Features` supplies the demo user's targeting context.
4. `Services` selects the provider and executes each request.
5. `Resilience` defines the Polly strategies and their order.
6. `wwwroot` presents results and events.
7. The test project documents behaviour through scenarios.

The implementation plan and stage status are tracked in `PLAN.md`. Explanations and potential project applications are in `docs/LEARNINGS.md`; the presentation guide is in `docs/DEMO.md`. Completed checks and optional browser/Live verification scripts are documented in `docs/VALIDATION.md`.

All project text, documentation, code and comments use English. `PLAN.md` is the only exception and remains in Romanian. The UI uses the `en-GB` locale for numbers and dates.

## References

- [Polly — strategies](https://www.pollydocs.org/strategies/index.html)
- [Polly — Dependency Injection](https://www.pollydocs.org/advanced/dependency-injection.html)
- [Microsoft Feature Management](https://learn.microsoft.com/en-us/azure/azure-app-configuration/feature-management-dotnet-reference)
- [OpenWeather — current weather](https://openweathermap.org/current)
- [WeatherAPI.com — documentation](https://www.weatherapi.com/docs/)
- [Polly-Samples examples](https://github.com/App-vNext/Polly-Samples)
