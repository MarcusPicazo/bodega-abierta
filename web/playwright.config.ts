import { defineConfig, devices } from "@playwright/test";

// E2E_BASE_URL points the full-stack specs at a running stack (CI); without it, the app runs against the mock API.
const external = process.env.E2E_BASE_URL;

export default defineConfig({
  testDir: "e2e",
  workers: 1,
  forbidOnly: !!process.env.CI,
  // The full-stack run changes a real database, so a second try would not start from the same place.
  retries: process.env.CI && !external ? 1 : 0,
  reporter: process.env.CI ? [["github"], ["list"]] : "list",
  use: { ...devices["Pixel 7"], locale: "es-MX", timezoneId: "America/Mexico_City", baseURL: external ?? "http://localhost:3100", trace: "retain-on-failure" },
  testMatch: external ? "full-stack.spec.ts" : "app.spec.ts",
  webServer: external
    ? undefined
    : [
        { command: "node mock/server.mjs", port: 5180, env: { PORT: "5180" } },
        { command: "npx next start -p 3100", port: 3100, env: { API_URL: "http://localhost:5180" } },
      ],
});
