# Team presentation — 10–15 minutes

## Preparation

1. Start the application in Development and open the home page.
2. Use Simulated mode for the resilience demonstration: no keys, internet access or real incidents are required.
3. Open `featureflags.json` in the editor. Defaults: Targeting, Ana in BetaTesters and fallback enabled.
4. Run `dotnet test WeatherResilienceDemo.slnx` before the session.
5. Restart the application before the Circuit Breaker section to clear its history.

## 1. Context — one minute

"We are migrating from A to B. Feature Management decides who uses B. Polly decides how we respond when B is slow or unavailable." Show the B → A flow and explain why the final provider can differ from the selected provider.

## 2. Feature flag selection — two minutes

- Ana, Simulated, Healthy: B is selected through group membership.
- Copy the Boolean example into the active file, then set NewProviderV2.enabled=false.
- Once the change is detected, the next request uses A without restarting.
- Set it back to true. Show the two flag decisions displayed in the result.

## 3. Retry — two minutes

- Ana, Transient, Polly disabled: one call, HTTP 503 and no fallback.
- The same scenario with Polly enabled: three attempts, two retries and then success from B.
- Show the timeline and delays. Explain backoff, jitter and eligible failure types.

## 4. Timeout and Fallback — two minutes

- Slow, Polly enabled: each B attempt is limited to two seconds; A provides the result.
- Show the selected provider, final source and Fallback used = Yes.
- Set EnableFallbackProvider.enabled=false and repeat: HTTP 504.
- Enable fallback again. BothUnavailable returns HTTP 503 without fabricated data or recursion.

## 5. Circuit Breaker — three minutes

Restart the application before this experiment. Use Boolean configuration with NewProviderV2=true and EnableFallbackProvider=true.

1. Run Unavailable three times. Each B operation makes up to three attempts and falls back to A.
2. B's circuit becomes Open. Show that A and the Live circuits remain Closed.
3. Run another request during the break: no attempts are made to B; A responds directly.
4. Wait ten seconds, select Healthy and run again. The timeline shows HalfOpen followed by Closed.

Explain that recent successes within the 30-second window can prevent the 100% failure threshold from being reached. This breaker measures operations after retry, rather than individual attempts.

## 6. Percentage versus Targeting — two minutes

- Copy `examples/flags-percentage.json` into `featureflags.json` and wait for the change to be detected.
- Select Visitor and run the batch of 20 simulated requests. The distribution need not be exactly 90/10; we count the flag's selection.
- Copy `examples/flags-targeting.json`, then repeat with the same identity. Selection remains consistent.
- Ana gets B through the BetaTesters group, regardless of the default 10% rollout.

## Closing — one minute

Show a Live call if both keys are configured and the services are available. Highlight that external APIs can return different values and update times.

Discuss two applications in your project, such as migrating an integration and protecting an endpoint that depends on a slow service. Cover the tradeoffs: additional traffic, latency, idempotency, threshold configuration and removing temporary flags.

Finally, restore the Targeting example with fallback enabled. Add your personal observations to LEARNINGS.md and record the presentation date after the session.
