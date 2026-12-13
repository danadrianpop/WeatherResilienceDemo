"use strict";

const el = id => document.getElementById(id);
const providerName = value => ({ openWeather: "OpenWeather (A)", weatherApi: "WeatherAPI.com (B)" }[value] ?? value);
const number = value => new Intl.NumberFormat("en-GB", { maximumFractionDigits: 1 }).format(value);
let activeController = null;
let demoAvailable = true;

function status(text, kind = "") {
  el("result-status").textContent = text;
  el("result-status").className = `status-chip ${kind}`;
}

function notice(message) {
  el("app-alert").textContent = message;
  el("app-alert").hidden = !message;
}

function selectedMode() {
  return document.querySelector('input[name="mode"]:checked').value;
}

function syncMode() {
  const live = selectedMode() === "live";
  el("scenario").disabled = live || !demoAvailable;
  if (live) el("scenario").value = "healthy";
  el("mode-help").textContent = live
    ? "Real provider calls. API keys must be configured in User Secrets."
    : "Local data and controlled failures. No external APIs are called.";
  el("batch-button").disabled = live || !demoAvailable;
}

function busy(value, batch = false) {
  for (const control of document.querySelectorAll("#experiment-form input, #experiment-form select, #run-button, #batch-button, #refresh-state"))
    control.disabled = value;
  el("cancel-button").hidden = !value;
  el("cancel-button").disabled = false;
  el("run-button").textContent = value && !batch ? "Experiment running…" : "Run experiment ↗";
  if (!value) syncMode();
}

function parameters(overrides = {}) {
  return new URLSearchParams({
    city: el("city").value,
    user: demoAvailable ? el("user").value : "visitor",
    mode: selectedMode(),
    scenario: el("scenario").value,
    resilience: String(el("resilience").checked),
    ...overrides
  });
}

function renderCircuits(circuits) {
  el("circuits").replaceChildren(...circuits.map(circuit => {
    const node = document.createElement("div");
    node.className = "circuit";
    const mode = document.createElement("small");
    mode.textContent = circuit.mode === "live" ? "LIVE" : "SIMULATED";
    const provider = document.createElement("strong");
    provider.textContent = providerName(circuit.provider);
    const state = document.createElement("span");
    state.className = `circuit-state ${circuit.state.toLowerCase()}`;
    state.textContent = circuit.state;
    node.append(mode, provider, state);
    return node;
  }));
}

function renderEvents(events) {
  el("timeline").replaceChildren(...events.map(event => {
    const row = document.createElement("div");
    row.className = "event";
    row.dataset.type = event.type;
    for (const [className, text] of [["event-time", `+${number(event.elapsedMs)} ms`], ["event-provider", event.provider], ["event-message", event.message]]) {
      const span = document.createElement("span");
      span.className = className;
      span.textContent = text;
      row.append(span);
    }
    return row;
  }));
}

function renderResponse(data, httpStatus) {
  el("empty-result").hidden = true;
  const diagnostics = data.diagnostics;
  if (!diagnostics) throw new Error(data.detail ?? data.title ?? "The application response is invalid.");
  const weather = data.weather;
  el("weather-result").hidden = !weather;
  el("request-error").hidden = !data.error;
  el("request-error").textContent = data.error ?? "";
  el("request-diagnostics").hidden = false;
  status(data.error ? `HTTP ${httpStatus}` : diagnostics.fallbackUsed ? "Success via fallback" : "Success", data.error ? "error" : "success");
  if (weather) {
    el("reading-city").textContent = weather.city;
    el("reading-time").textContent = `Weather data: ${new Date(weather.observedAtUtc).toLocaleString("en-GB")}`;
    el("data-mode").textContent = diagnostics.mode === "live" ? "LIVE DATA" : "SIMULATED DATA";
    el("temperature").textContent = number(weather.temperatureC);
    el("humidity").textContent = `${weather.humidityPercent}%`;
    el("wind").textContent = `${number(weather.windSpeedKph)} km/h`;
    el("final-provider").textContent = providerName(weather.provider);
  }
  el("selected-provider").textContent = providerName(diagnostics.selectedProvider);
  el("duration").textContent = `${number(diagnostics.durationMs)} ms`;
  el("attempts").textContent = `${diagnostics.attempts.OpenWeather ?? 0} / ${diagnostics.attempts.WeatherApi ?? 0}`;
  el("fallback").textContent = diagnostics.fallbackUsed ? "Yes" : "No";
  for (const [id, value] of [["new-provider-flag", diagnostics.features.newProviderV2], ["fallback-flag", diagnostics.features.enableFallbackProvider]]) {
    el(id).textContent = String(value);
    el(id).className = value ? "flag-on" : "flag-off";
  }
  el("request-id").textContent = diagnostics.requestId;
  el("scenario-hint").textContent = !diagnostics.resilience
    ? "Polly is disabled for this comparison: one call, without retry, Polly timeout or fallback."
    : diagnostics.selectedProvider === "openWeather" && ["transient", "slow", "unavailable"].includes(diagnostics.scenario)
      ? "This scenario affects B, but the flag selected A. Choose Ana or change NewProviderV2 to observe the failure."
      : "The selected provider and flag decisions remain unchanged throughout this request.";
  renderEvents(diagnostics.events);
  renderCircuits(diagnostics.circuits);
}

el("experiment-form").addEventListener("submit", async event => {
  event.preventDefault();
  const query = parameters();
  activeController = new AbortController();
  busy(true);
  notice("");
  status("Running…", "busy");
  el("weather-result").hidden = true;
  el("request-error").hidden = true;
  el("request-diagnostics").hidden = true;
  el("empty-result").hidden = true;
  el("timeline").replaceChildren();
  el("request-id").textContent = "";
  try {
    const response = await fetch(`/api/weather?${query}`, { signal: activeController.signal });
    renderResponse(await response.json(), response.status);
  } catch (error) {
    if (error.name === "AbortError") {
      status("Cancelled");
      notice("The request was cancelled. User cancellation does not trigger fallback.");
    } else {
      status("Error", "error");
      notice(error.message);
    }
  } finally {
    activeController = null;
    busy(false);
  }
});

el("cancel-button").addEventListener("click", () => activeController?.abort());
document.querySelectorAll('input[name="mode"]').forEach(input => input.addEventListener("change", syncMode));

async function refreshState() {
  const response = await fetch("/api/demo/state");
  if (response.status === 404) {
    demoAvailable = false;
    document.querySelectorAll(".demo-control").forEach(node => node.hidden = true);
    document.querySelector('input[name="mode"][value="live"]').checked = true;
    el("credential-status").textContent = "Live mode · anonymous identity";
    syncMode();
    return;
  }
  if (!response.ok) throw new Error("Could not load the demo state.");
  const data = await response.json();
  renderCircuits(data.circuits);
  el("credential-status").textContent = `Local keys: OpenWeather ${data.credentials.openWeatherConfigured ? "✓" : "—"} · WeatherAPI ${data.credentials.weatherApiConfigured ? "✓" : "—"}`;
}

el("refresh-state").addEventListener("click", () => refreshState().catch(error => notice(error.message)));
el("batch-button").addEventListener("click", async () => {
  if (selectedMode() !== "simulated") return;
  const query = parameters({ mode: "simulated", scenario: "healthy" });
  activeController = new AbortController();
  busy(true, true);
  const counts = { openWeather: 0, weatherApi: 0, failed: 0, completed: 0 };
  try {
    for (let i = 0; i < 20; i++) {
      const response = await fetch(`/api/weather?${query}`, { signal: activeController.signal });
      const data = await response.json();
      if (!data.diagnostics) throw new Error(data.detail ?? "The experiment could not be completed.");
      counts[data.diagnostics.selectedProvider]++;
      counts.completed++;
      if (!response.ok) counts.failed++;
      el("batch-result").textContent = `${counts.completed}/20 · Selected A: ${counts.openWeather} · Selected B: ${counts.weatherApi} · Final errors: ${counts.failed}`;
    }
    await refreshState();
  } catch (error) {
    if (error.name === "AbortError") el("batch-result").textContent += " · Batch cancelled";
    else notice(error.message);
  } finally {
    activeController = null;
    busy(false);
  }
});

async function initialize() {
  const response = await fetch("/api/cities");
  if (!response.ok) throw new Error("Could not load the list of cities.");
  const cities = await response.json();
  el("city").replaceChildren(...cities.map(city => new Option(city.name, city.id)));
  await refreshState();
  syncMode();
}
initialize().catch(error => notice(error.message));
