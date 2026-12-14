# WeatherResilienceDemo

WeatherResilienceDemo is a .NET proof of concept for rolling out a new weather provider and handling failures during the rollout. Microsoft Feature Management selects **OpenWeather (A)** or **WeatherAPI.com (B)** for each request. Polly controls retries, timeouts, circuit breaking and fallback from B to A. The browser shows which provider was selected, which one returned the result and what happened along the way.

## Run locally

Install the **.NET 11 SDK** and run this command from the repository root.

```powershell
dotnet run --project WeatherResilienceDemo/WeatherResilienceDemo.csproj --launch-profile http
```

Open [Weather Lab](http://localhost:5062). In Visual Studio, open [the solution](WeatherResilienceDemo/WeatherResilienceDemo.slnx), select the **http** launch profile and press **F5**. The ASP.NET Core app serves both the API and the HTML, CSS and JavaScript frontend. **Simulated** mode works without provider keys.

## Enable live weather

From the repository root, store the provider keys using .NET User Secrets and restart the app. Then select **Live** in the browser.

```powershell
dotnet user-secrets set "WeatherProviders:OpenWeather:ApiKey" "YOUR_OPENWEATHER_KEY" --project WeatherResilienceDemo/WeatherResilienceDemo.csproj
dotnet user-secrets set "WeatherProviders:WeatherApi:ApiKey" "YOUR_WEATHERAPI_KEY" --project WeatherResilienceDemo/WeatherResilienceDemo.csproj
```

## Architecture

The ASP.NET Core controllers pass weather requests to `WeatherService`. It evaluates the flags in [featureflags.json](WeatherResilienceDemo/featureflags.json) and executes the selected provider through Polly when protection is enabled. Both providers return a common weather model. In Simulated mode, the same selection and resilience logic runs against controlled responses.

```mermaid
flowchart LR
    Browser["Browser"] -->|GET /api/weather| API["ASP.NET Core controllers"]
    API --> Service["WeatherService"]
    Flags["Feature flags"] -->|Provider choice and fallback permission| Service
    Service --> Polly["Polly pipelines"]
    Polly -->|Simulated| Simulator["Local weather simulator"]
    Polly -->|Live| Providers["OpenWeather (A) / WeatherAPI.com (B)"]
```

## Demo

1. For a predictable starting point, copy the [Targeting example](WeatherResilienceDemo/examples/flags-targeting.json) into [featureflags.json](WeatherResilienceDemo/featureflags.json). This selects B for Ana and enables fallback. Keep a copy of your active flags if you want to restore them after the demo.
2. Select **Ana — BetaTesters**, **Simulated** and **Everything works**. Leave **Polly protection** enabled and click **Run experiment**. WeatherAPI.com (B) is selected and succeeds on the first attempt.
3. Switch to **B: two failures, then success**. The timeline shows two retries and a successful third attempt. Turn off **Polly protection** and run the same scenario to see a single attempt return HTTP 503.
4. Turn Polly back on and select **B: continuously unavailable**. Compare **Selected provider** (B) with **Result source** (A). **Fallback used** shows **Yes**.

The [feature flag examples](WeatherResilienceDemo/examples/) cover Boolean flags, Percentage, Targeting, group exclusion, combined Targeting and Percentage, and TimeWindow. Save an example as `featureflags.json` and send a new request to try it without restarting the app.

## Tests and documentation

Run the integration tests from the repository root. They use simulated responses and a virtual clock.

```powershell
dotnet test WeatherResilienceDemo/WeatherResilienceDemo.slnx
```

- [Application guide](WeatherResilienceDemo/README.md) for API routes, rollout rules and Polly strategy order
- [Team demo](WeatherResilienceDemo/docs/DEMO.md) for a 10–15 minute walkthrough
- [Key learnings](WeatherResilienceDemo/docs/LEARNINGS.md) for tradeoffs and potential project applications
- [Implementation plan (Romanian)](WeatherResilienceDemo/PLAN.md)
