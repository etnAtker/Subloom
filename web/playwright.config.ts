import { defineConfig } from "@playwright/test";
import { randomUUID } from "node:crypto";
export default defineConfig({
  testDir: "e2e",
  timeout: 30000,
  expect: { timeout: 4000 },
  use: {
    channel: process.env.BROWSER_CHANNEL || "msedge",
    baseURL: "http://127.0.0.1:5197",
    permissions: ["clipboard-write", "clipboard-read"],
  },
  webServer: {
    cwd: "../dist",
    command: "dotnet Subloom.Host.dll --urls http://127.0.0.1:5197",
    env: { DATA_DIR: "../.agent-tmp/test-" + randomUUID() },
    url: "http://127.0.0.1:5197",
    stdout: "ignore",
  },
});
