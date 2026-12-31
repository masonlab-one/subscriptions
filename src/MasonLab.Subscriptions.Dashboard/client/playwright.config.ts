import { defineConfig } from '@playwright/test';

// Runs the sample host (the dashboard with one added page) twice, as is and as an API-only app with its own dashboard
// sign-in, and checks both in Chromium.
const port = 5297;
export const signInPort = 5298;
const sample = 'dotnet run --project ../../../samples/MasonLab.Subscriptions.Dashboard.Sample -c Release -f net11.0 --no-launch-profile';

export default defineConfig({
  testDir: 'e2e',
  forbidOnly: !!process.env['CI'],
  reporter: process.env['CI'] ? 'github' : 'list',
  use: {
    baseURL: `http://127.0.0.1:${port}`,
    browserName: 'chromium',
    launchOptions: process.env['PLAYWRIGHT_CHROMIUM_PATH'] ? { executablePath: process.env['PLAYWRIGHT_CHROMIUM_PATH'] } : {},
  },
  webServer: [
    {
      command: `${sample} --urls http://127.0.0.1:${port}`,
      url: `http://127.0.0.1:${port}/subscriptions/api/pages`,
      timeout: 180_000,
      reuseExistingServer: !process.env['CI'],
    },
    {
      command: `${sample} --no-build --urls http://127.0.0.1:${signInPort} --Sample:SignIn=true`,
      url: `http://127.0.0.1:${signInPort}/dashboard-sign-in`,
      timeout: 180_000,
      reuseExistingServer: !process.env['CI'],
    },
  ],
});
