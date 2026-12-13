# Key learnings and project applications

This document describes behaviours verified by the PoC. After each session, add your own observations, surprises and potential applications in your team's project. The implementation is a starting point for studying and explaining the experiments.

## Polly

### Retry

A transient error does not necessarily require abandoning an operation. The Transient scenario fails on its first two attempts and succeeds on the third. Without Polly, the same request fails immediately. Two retries mean three total attempts, not two.

Exponential backoff and jitter reduce synchronised retries across clients. A server can provide Retry-After, which the client respects within the total time budget. Invalid keys or data are not repaired by repeating the request.

**Potential application:** integrations with external services that experience short interruptions. All external operations in this PoC use GET. For commands or payments, assess idempotency before enabling retries.

### Timeout

A per-attempt timeout limits one call; the total timeout limits the entire flow, including delays and fallback. A retry strategy wrapping the per-attempt timeout can try again after an attempt expires. The outer total timeout stops the whole flow.

Polly uses cooperative cancellation: the token must be passed to HttpClient and Task.Delay. HttpClient has an infinite timeout here so that an implicit timeout does not overlap with the explicitly configured timeouts.

**Potential application:** setting latency budgets for endpoints that depend on other services.

### Circuit Breaker

A circuit breaker prevents unnecessary calls to a struggling dependency. It does not perform retries itself. State must be retained across requests and separated by dependency. In this PoC, simulated failures cannot open a Live circuit.

The chosen order is Circuit Breaker → Retry → Timeout: a failure observed by the circuit represents a logical operation after retries. Placing the breaker inside retry could make it count individual attempts instead. The choice changes the meaning of the metrics and should match the intended behaviour.

The 100% threshold and minimum of three operations are teaching values. With recent successes, three failures do not guarantee that the circuit opens. HalfOpen permits a recovery probe after the break; success closes the circuit.

**Potential application:** protecting the application and an unavailable dependency, with thresholds based on traffic and service objectives.

### Fallback

An alternative provider can keep a feature available. Fallback runs after B's operation fails or when B's circuit is already open. A has its own pipeline and can also fail. A's success does not count as B's success.

Providers can have different update times and values. We display the source and timestamp, and do not fabricate weather data if both fail. User cancellation does not trigger an alternative call.

**Potential application:** migrating between providers or offering degraded functionality explicitly accepted by the business.

## Microsoft Feature Management

### Separating release from deployment

Both integrations are deployed in the application, while NewProviderV2 selects which integration handles a request. EnableFallbackProvider independently controls the use of the reserve provider. Feature selection and failure handling are separate responsibilities.

**Potential application:** releasing a new client, integration or alternative implementation without an immediate global switch.

### Percentage and Targeting

Percentage is probabilistic at evaluation time. It does not guarantee an exact distribution in a small batch or a consistent experience for the same user. Targeting considers users, groups and consistent allocation based on identity.

Decisions are evaluated once per request. A retry must not change providers through another random evaluation. Groups in this lab are mapped in the backend, but selecting a UI identity is not real authentication.

**Potential application:** internal team testing followed by a gradual rollout to identifiable users or tenants.

### Dynamic configuration

A JSON change takes effect after file change detection and definition cache invalidation. It is not synchronous or instantaneous and does not interrupt an in-flight request. A snapshot retains evaluations for the same request.

Only feature flags are reloaded in this PoC. Changes to keys or Polly settings require a restart. A distributed application also needs to account for configuration propagation, observability and removing temporary flags.

**Potential application:** quickly disabling a new integration and controlling its rollout through a refresh mechanism appropriate for the deployment environment.

## Tradeoffs

- Single process: circuit states and statistics are not distributed and are lost on restart.
- The simulator verifies application logic rather than data quality or provider SLAs.
- Fallback improves availability but can increase latency and the number of calls.
- Retries and fallbacks can amplify traffic; the total budget and failure predicates are essential.
- The PoC runs locally; authentication, authorisation and deployment require separate design.

## Complete after studying the experiments

| Experiment | Personal observation | Potential project application | Limitations / questions |
| --- | --- | --- | --- |
| Retry and backoff | To complete | To complete | To complete |
| Per-attempt / total timeout | To complete | To complete | To complete |
| Circuit breaking and recovery | To complete | To complete | To complete |
| Feature-controlled fallback | To complete | To complete | To complete |
| Percentage / Targeting | To complete | To complete | To complete |

For the professional development goal, complete your own observations and identify at least two concrete applications in your team's project. Record the knowledge-sharing session after it takes place, not in advance.
