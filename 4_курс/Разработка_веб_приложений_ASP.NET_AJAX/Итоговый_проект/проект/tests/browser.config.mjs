import { defineConfig } from '@playwright/test';

export default defineConfig({
  testMatch: '**/*.spec.mjs',
  workers: 1,
  timeout: 60_000,
  expect: { timeout: 12_000 },
  reporter: 'list',
  outputDir: process.env.KANBAN_TEST_OUTPUT_DIR,
  use: {
    baseURL: process.env.KANBAN_BROWSER_URL,
    connectOptions: process.env.KANBAN_PLAYWRIGHT_WS
      ? { wsEndpoint: process.env.KANBAN_PLAYWRIGHT_WS }
      : undefined,
    viewport: { width: 1440, height: 1000 },
    locale: 'ru-RU',
    trace: 'retain-on-failure',
  },
});
