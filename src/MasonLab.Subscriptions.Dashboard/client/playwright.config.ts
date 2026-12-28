import { defineConfig } from '@playwright/test';

// Runs the sample host (the dashboard with one added page) and checks it in Chromium.
const port = 5297;

export default defineConfig({
  testDir: 'e2e',
  forbidOnly: !!process.env['CI'],
  reporter: process.env['CI'] ? 'github' : 'list',
  use: {
    baseURL: `http://127.0.0.1:${port}`,
    browserName: 'chromium',
    launchOptions: process.env['PLAYWRIGHT_CHROMIUM_PATH'] ? { executablePath: process.env['PLAYWRIGHT_CHROMIUM_PATH'] } : {},
  },
  webServer: {
    command: `dotnet run --project ../../../samples/MasonLab.Subscriptions.Dashboard.Sample -c Release -f net11.0 --no-launch-profile --urls http://127.0.0.1:${port}`,
    url: `http://127.0.0.1:${port}/subscriptions/api/pages`,
    timeout: 180_000,
    reuseExistingServer: !process.env['CI'],
  },
});
