import { defineConfig, devices } from '@playwright/test';
import { nxE2EPreset } from '@nx/playwright/preset';

/**
 * Guest app E2E (task 3.2) against the Docker Compose stack: the guest app on its own origin (http://localhost:4300,
 * nginx's guest server) and, for the staff steps that create a guest's access, the staff origin (http://localhost:4200).
 * `docker compose up -d --wait` first; the demo data of the dev seed provides the in-house guests.
 */
const guestURL = process.env['GUEST_BASE_URL'] || 'http://localhost:4300';

export default defineConfig({
  ...nxE2EPreset(import.meta.dirname, { testDir: './src' }),
  workers: 1,
  retries: 0,
  fullyParallel: false,
  use: {
    baseURL: guestURL,
    locale: 'en-US',
    trace: 'retain-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
});
