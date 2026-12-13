// Requires a locally running Development instance and configured User Secrets.
// Temporarily disables NewProviderV2, then restores the original file in finally.
// Run while no one else is editing featureflags.json.
const fs = require("node:fs/promises");
const path = require("node:path");
const assert = require("node:assert/strict");
const base = process.env.WEATHER_LAB_URL || "http://127.0.0.1:5080";
const flagsPath = path.resolve(__dirname, "../featureflags.json");
const pause = ms => new Promise(resolve => setTimeout(resolve, ms));

async function request(mode) {
  const response = await fetch(`${base}/api/weather?city=bucharest&user=ana&mode=${mode}`, {
    signal: AbortSignal.timeout(25000)
  });
  return { status: response.status, data: await response.json() };
}

async function waitForProvider(provider) {
  for (let i = 0; i < 40; i++) {
    const result = await request("simulated");
    if (result.data.diagnostics?.selectedProvider === provider) return;
    await pause(100);
  }
  throw new Error("The feature flag change was not detected.");
}

(async () => {
  const original = await fs.readFile(flagsPath, "utf8");
  let modified = null;
  const checks = [];
  try {
    const flags = JSON.parse(original);
    const newProvider = flags.feature_management.feature_flags.find(flag => flag.id === "NewProviderV2");
    newProvider.enabled = true;
    delete newProvider.conditions;
    modified = JSON.stringify(flags, null, 2) + "\n";
    await fs.writeFile(flagsPath, modified);
    await waitForProvider("weatherApi");
    const b = await request("live");
    checks.push({ provider: "WeatherAPI.com", status: b.status,
      finalProvider: b.data.weather?.provider ?? null, error: b.data.error ?? null });

    newProvider.enabled = false;
    modified = JSON.stringify(flags, null, 2) + "\n";
    await fs.writeFile(flagsPath, modified);
    await waitForProvider("openWeather");
    const a = await request("live");
    checks.push({ provider: "OpenWeather", status: a.status,
      finalProvider: a.data.weather?.provider ?? null, error: a.data.error ?? null });
  } finally {
    // Avoid overwriting a concurrent manual edit.
    const current = await fs.readFile(flagsPath, "utf8");
    if (current === modified) await fs.writeFile(flagsPath, original);
    else if (current !== original) throw new Error("The configuration was edited concurrently; check featureflags.json manually.");
  }
  console.log(JSON.stringify({ liveChecks: checks, originalConfigurationRestored: true }, null, 2));
  assert.equal(checks[0]?.status, 200, "WeatherAPI.com live request failed");
  assert.equal(checks[0]?.finalProvider, "weatherApi", "WeatherAPI.com must succeed without fallback");
  assert.equal(checks[1]?.status, 200, "OpenWeather live request failed");
  assert.equal(checks[1]?.finalProvider, "openWeather");
})().catch(error => { console.error(error.message); process.exitCode = 1; });
