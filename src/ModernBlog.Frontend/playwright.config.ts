import { mkdirSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { defineConfig, devices } from '@playwright/test';

/**
 * End-to-end tests run against their own, throw-away stack. Nothing here can touch a developer database:
 *  - `npm run e2e` (scripts/e2e.mjs) creates a unique directory under the OS temp folder and removes it afterwards;
 *  - this config refuses to run unless that directory is inside the OS temp folder;
 *  - the APIs use ports that differ from the everyday dev ports (5280 / 5173), and `reuseExistingServer` is off,
 *    so Playwright fails instead of attaching to a server a developer already has running.
 */
const runDir = process.env.E2E_RUN_DIR;
if (!runDir) {
  throw new Error('Run the end-to-end tests with `npm run e2e` so that an isolated temp directory is created for the database.');
}

const tempRoot = path.resolve(os.tmpdir());
const resolvedRunDir = path.resolve(runDir);
if (!resolvedRunDir.startsWith(tempRoot + path.sep)) {
  throw new Error(`Refusing to run: E2E_RUN_DIR (${resolvedRunDir}) is not inside the OS temp directory (${tempRoot}).`);
}
mkdirSync(resolvedRunDir, { recursive: true });

const database = path.join(resolvedRunDir, 'e2e.db');
const apiProject = path.resolve(import.meta.dirname, '../ModernBlog.Api/ModernBlog.Api.csproj');

const DEV_API = 'http://127.0.0.1:5290';
const PROD_API = 'http://127.0.0.1:5291';
const DEV_UI = 'http://localhost:5174';
const PROD_UI = 'http://localhost:5175';

// The runner (scripts/e2e.mjs) builds the API first; --no-build stops the two instances racing on the output.
const apiCommand = `dotnet run -c Release --no-build --no-launch-profile --project "${apiProject}"`;
const commonApiEnv = {
  Bearer__Providers__Keycloak__Enabled: 'false',
  ConnectionStrings__DefaultConnection: `Data Source=${database}`,
  Logging__Console__FormatterName: 'simple',
  Logging__LogLevel__Default: 'Warning',
};

export default defineConfig({
  testDir: './e2e',
  fullyParallel: false,
  workers: 1,
  retries: 0,
  timeout: 30_000,
  expect: { timeout: 7_500 },
  reporter: [['list'], ['html', { open: 'never' }]],
  use: {
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    channel: process.env.PW_CHANNEL ?? (process.env.CI ? undefined : 'chrome'),
  },
  projects: [
    // A Development environment: the API's development-only identity lets the author use every feature.
    { name: 'development', testMatch: /.*\.dev\.spec\.ts/, use: { ...devices['Desktop Chrome'], baseURL: DEV_UI } },
    // A non-Development environment: no identity exists, so authoring must be unreachable.
    { name: 'production', testMatch: /.*\.prod\.spec\.ts/, use: { ...devices['Desktop Chrome'], baseURL: PROD_UI } },
  ],
  webServer: [
    {
      command: apiCommand,
      url: `${DEV_API}/health`,
      reuseExistingServer: false,
      timeout: 180_000,
      env: {
        ...commonApiEnv,
        ASPNETCORE_ENVIRONMENT: 'Development',
        Bearer__Mode: 'Disabled',
        ASPNETCORE_URLS: DEV_API,
        Database__MigrateOnStartup: 'true',
        Development__EnableCurrentUser: 'true',
        Development__UserId: 'e2e-user',
      },
    },
    {
      // Same temp database, so public content created through the Development API is visible here.
      // Migrations are left to the Development instance to avoid two processes racing for the migration lock.
      command: apiCommand,
      url: `${PROD_API}/health`,
      reuseExistingServer: false,
      timeout: 180_000,
      env: {
        ...commonApiEnv,
        ASPNETCORE_ENVIRONMENT: 'Production',
        Bearer__Mode: 'Enforced',
        ASPNETCORE_URLS: PROD_API,
        Database__MigrateOnStartup: 'false',
        // Deliberately set: both must be ignored outside Development.
        Development__EnableCurrentUser: 'true',
        Development__EnableOpenApi: 'true',
        Development__UserId: 'e2e-user',
      },
    },
    // Vite 8 refuses two dev servers for one project by default; these are intentionally separate instances.
    { command: 'npm run dev -- --bypass-lock', url: DEV_UI, reuseExistingServer: false, timeout: 60_000, env: { VITE_PORT: '5174', API_PROXY_TARGET: DEV_API } },
    { command: 'npm run dev -- --bypass-lock', url: PROD_UI, reuseExistingServer: false, timeout: 60_000, env: { VITE_PORT: '5175', API_PROXY_TARGET: PROD_API } },
  ],
});
