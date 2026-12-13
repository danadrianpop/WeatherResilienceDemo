// Optional UI check. Install Playwright in the ignored artifacts/browser directory:
// npm.cmd install --prefix ../artifacts/browser playwright --no-save --package-lock=false --ignore-scripts
const { chromium } = require("../../artifacts/browser/node_modules/playwright");
const fs = require("node:fs/promises");
const path = require("node:path");
const assert = require("node:assert/strict");

(async () => {
  const browser = await chromium.launch({
    executablePath: process.env.CHROME_PATH || "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe",
    headless: true
  });
  const errors = [];
  try {
    const page = await browser.newPage({ viewport: { width: 1440, height: 1100 } });
    page.on("pageerror", error => errors.push(error.message));
    await page.goto(process.env.WEATHER_LAB_URL || "http://127.0.0.1:5080");
    await page.waitForFunction(() => document.querySelectorAll(".circuit").length === 4);
    await page.getByRole("button", { name: /Run experiment/ }).click();
    await page.waitForFunction(() => document.querySelector("#result-status").textContent === "Success");
    assert.match(await page.locator("#final-provider").innerText(), /WeatherAPI/);
    assert.equal(await page.locator("#attempts").innerText(), "0 / 1");

    await page.selectOption("#scenario", "transient");
    await page.getByRole("button", { name: /Run experiment/ }).click();
    await page.waitForFunction(() => document.querySelector("#attempts").textContent === "0 / 3");
    assert.equal(await page.locator('.event[data-type="retry"]').count(), 2);

    await page.locator("#resilience").uncheck();
    await page.getByRole("button", { name: /Run experiment/ }).click();
    await page.waitForFunction(() => document.querySelector("#result-status").textContent === "HTTP 503");
    assert.equal(await page.locator("#attempts").innerText(), "0 / 1");

    await page.locator("#resilience").check();
    await page.selectOption("#scenario", "unavailable");
    await page.getByRole("button", { name: /Run experiment/ }).click();
    await page.waitForFunction(() => document.querySelector("#result-status").textContent === "Success via fallback");
    assert.match(await page.locator("#final-provider").innerText(), /OpenWeather/);
    assert.equal(await page.locator("#fallback").innerText(), "Yes");

    const screenshots = path.resolve(__dirname, "../../artifacts/screenshots");
    await fs.mkdir(screenshots, { recursive: true });
    await page.screenshot({ path: path.join(screenshots, "desktop.png"), fullPage: true });
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth > innerWidth), false);

    await page.selectOption("#scenario", "healthy");
    await page.getByRole("button", { name: "Run 20 requests" }).click();
    await page.waitForFunction(() => document.querySelector("#batch-result").textContent.startsWith("20/20"));
    assert.match(await page.locator("#batch-result").innerText(), /Selected B: 20/);

    await page.getByRole("radio", { name: "Live", exact: true }).check();
    assert.equal(await page.locator("#scenario").isDisabled(), true);
    assert.equal(await page.locator("#batch-button").isDisabled(), true);
    await page.getByRole("radio", { name: "Simulated", exact: true }).check();
    await page.selectOption("#scenario", "slow");
    await page.getByRole("button", { name: /Run experiment/ }).click();
    await page.getByRole("button", { name: "Cancel", exact: true }).click();
    await page.waitForFunction(() => document.querySelector("#result-status").textContent === "Cancelled");

    await page.setViewportSize({ width: 390, height: 844 });
    await page.selectOption("#scenario", "healthy");
    await page.getByRole("button", { name: /Run experiment/ }).click();
    await page.waitForFunction(() => document.querySelector("#result-status").textContent === "Success");
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth > innerWidth), false);
    await page.screenshot({ path: path.join(screenshots, "mobile.png"), fullPage: true });
    assert.deepEqual(errors, []);
    console.log("UI PASS: healthy, retry, baseline, fallback, batch, live controls, cancellation, desktop and mobile. No page errors or horizontal overflow.");
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
