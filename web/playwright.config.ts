import { defineConfig } from '@playwright/test'

// Needs `docker compose up -d` first; this starts the API and the web app itself.
// With E2E_BASE_URL set (the containerised stack), nothing is started.
const external = process.env.E2E_BASE_URL

export default defineConfig({
  testDir: './e2e',
  timeout: 90_000,
  use: { baseURL: external ?? 'http://localhost:5273' },
  webServer: external
    ? undefined
    : [
        {
          command: 'dotnet run --project ../src/TallyTheRoom.Api --launch-profile http',
          url: 'http://localhost:5280/health',
          reuseExistingServer: true,
          timeout: 120_000,
        },
        { command: 'npm run dev', url: 'http://localhost:5273', reuseExistingServer: true },
      ],
})
