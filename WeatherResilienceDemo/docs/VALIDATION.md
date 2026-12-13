# Validation — 15 November 2026

## Build and automated tests

- SDK: .NET 11.0.100; target net11.0.
- Polly.Extensions 8.9.1; Microsoft.FeatureManagement.AspNetCore 4.8.0.
- Build: zero errors and zero warnings; projects treat warnings as errors.
- Command: `dotnet test WeatherResilienceDemo.slnx --no-restore --disable-build-servers -v minimal`.
- Result: **35 passed, zero failed, zero skipped**.

Tests host the actual application in memory, with controlled HTTP clients and a virtual clock. They require neither internet access nor real keys. Coverage includes:

- normalisation of both providers' responses, units and UTC timestamps;
- invalid input and invalid weather responses;
- disabled flags, Percentage 0%/100%, groups and the default identity;
- JSON changes detected without restarting the application;
- retry succeeding on the third attempt and comparison without Polly;
- per-attempt and total timeouts;
- circuit opening, skipped calls and recovery through HalfOpen;
- isolation of circuits and concurrent requests' attempt counters;
- enabled/disabled fallback and failure of both providers without recursion;
- Retry-After for HTTP 429, connection errors and user cancellation;
- absence of keys and sensitive response bodies from output and logs;
- restricting demo controls in Production.

## Browser

Command: `node scripts/browser-smoke.cjs`, with a local Development instance running and Playwright installed separately for verification.

Result: **passed** in headless Chrome at desktop 1440×1100 and mobile 390×844 sizes. Checks cover healthy responses, retry, comparison without Polly, fallback, a batch of 20 requests, Live controls and cancellation. There were no page errors or horizontal overflow. Screenshots were visually inspected.

Playwright is optional and is not an application dependency. Install it from the application directory:

```powershell
npm.cmd install --prefix ../artifacts/browser playwright --no-save --package-lock=false --ignore-scripts
node scripts/browser-smoke.cjs
```

The script defaults to Chrome in its standard Windows installation directory. Optional `CHROME_PATH` and `WEATHER_LAB_URL` variables allow other locations or addresses. Screenshots are saved in the ignored `artifacts/screenshots` directory alongside the solution's projects.

## Live providers

Command: `node scripts/verify-live.cjs`.

| Provider | Response | Final source | Fallback required |
| --- | --- | --- | --- |
| WeatherAPI.com | HTTP 200 | WeatherAPI.com | No |
| OpenWeather | HTTP 200 | OpenWeather | No |

Keys were saved in User Secrets, outside the project. Verification temporarily changed the flag to select each provider directly, then restored the original file. Run this script when nobody else is editing `featureflags.json`. It makes real calls that consume API quota.

This result confirms that the integrations worked at the time of the test; it does not guarantee future availability or quotas.

## English language revision

The UI, API errors, resilience events, scripts, README and supporting documentation now use English. Code identifiers and comments use English as well. `PLAN.md` remains in Romanian, as requested. UI number and date formatting uses `en-GB`.

After the revision, all 35 automated tests passed again. The browser smoke check passed with the English labels on desktop and mobile, and the updated screenshots were visually inspected. The temporary application instance was stopped afterwards so it cannot lock the next Visual Studio rebuild. Live calls were not repeated because this revision only changes language and formatting.

## Personal follow-up

- Study the code and add your own observations to LEARNINGS.md.
- Identify concrete applications in your team's project.
- Deliver the presentation and record the date and feedback after the session.
