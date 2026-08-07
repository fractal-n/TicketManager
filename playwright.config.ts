import { defineConfig, devices } from "@playwright/test";

export default defineConfig({
  testDir: "./tests/e2e",

  // One Postgres, one seeded TM project, one board. Parallel specs would interleave transitions on
  // the same cards; scripts/verify.ps1 is sequential for the same reason.
  fullyParallel: false,
  workers: 1,
  retries: 0,
  forbidOnly: true,
  timeout: 30_000,

  // list with printSteps, so the output is one line per step and reads like verify.ps1's chain
  // block. No html reporter deliberately: validation.md takes pasted text, and a browser-only report
  // is the same thing that makes the Aspire dashboard invisible to an agent.
  reporter: [["list", { printSteps: true }]],

  use: {
    baseURL: process.env.TM_BASE_URL ?? "http://localhost:8080",
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
    video: "off",
  },

  projects: [{ name: "chromium", use: { ...devices["Desktop Chrome"] } }],

  // No webServer, deliberately: scripts/up.ps1 owns the stack, including --wait on the compose
  // healthchecks. A second owner would race it for port 8080.
});
