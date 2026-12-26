// Screenshots for docs/design/screenshots (task 2.12): the staff screens (light/dark, 1440/360 px, EN and TR), a load
// error with the offline banner, the demo shell and the isolation playground, the landing page (whole page), from a
// freshly seeded stack.
// Run in frontend/: `node tools/screenshots/take-screenshots.mjs` (BASE_URL, default http://localhost:4200; OUT, default
// ../docs/design/screenshots). CI runs it in the "Screenshots" workflow and uploads the files as an artifact.
// A screen that fails is reported and skipped; the exit code says whether any failed.
import { chromium } from '@playwright/test';
import fs from 'node:fs';

const BASE = process.env.BASE_URL ?? 'http://localhost:4200';
const OUT = process.env.OUT ?? '../docs/design/screenshots';
const failures = [];

/** Runs one screen; a failure is recorded and the next screen goes on. */
async function attempt(label, work) {
  try {
    await work();
  } catch (error) {
    failures.push(label);
    console.error(`FAILED ${label}: ${String(error).split('\n')[0]}`);
  }
}
const PASSWORD = 'Aurora-Demo-2026!';
fs.mkdirSync(OUT, { recursive: true });
const browser = await chromium.launch();

async function session({ user, width, theme, lang = 'en' }) {
  const context = await browser.newContext({
    viewport: { width, height: width === 360 ? 780 : 900 },
    deviceScaleFactor: width === 360 ? 2 : 1,
    colorScheme: theme,
    reducedMotion: 'reduce',
  });
  await context.addInitScript(
    ([l, t]) => {
      localStorage.setItem('hos.staff.language', l);
      localStorage.setItem('hos.staff.theme', t);
      localStorage.setItem('hos.demo.tourDone', 'true');
    },
    [lang, theme],
  );
  const page = await context.newPage();
  if (user) {
    await page.goto(`${BASE}/login`);
    await page.locator('input[type=email], input[autocomplete=username]').first().fill(user);
    await page.locator('input[type=password]').fill(PASSWORD);
    await page.locator('button[type=submit]').click();
    await page.waitForURL((u) => !u.pathname.startsWith('/login'));
  }
  return { context, page };
}

async function shot(page, name, { full = false } = {}) {
  await page.waitForLoadState('networkidle').catch(() => undefined);
  await page.waitForTimeout(1200);
  await page.screenshot({ path: `${OUT}/${name}.png`, fullPage: full });
  console.log('saved', name);
}

/** Opens a session, runs the work and always closes the context. */
async function screen(label, options, work) {
  await attempt(label, async () => {
    const { context, page } = await session(options);
    try {
      await work(page, context);
    } finally {
      await context.close();
    }
  });
}

const pages = [
  { user: 'manager@aurora.test', path: '/command-center', name: 'command-center' },
  { user: 'manager@aurora.test', path: '/room-board', name: 'room-board' },
  { user: 'manager@aurora.test', path: '/ops-timeline', name: 'ops-timeline' },
  { user: 'frontoffice@aurora.test', path: '/front-desk', name: 'front-desk' },
  { user: 'hk.supervisor@aurora.test', path: '/housekeeping/tasks', name: 'housekeeping-tasks' },
  { user: 'manager@aurora.test', path: '/maintenance/rooms', name: 'out-of-order' },
];
for (const { user, path, name } of pages) {
  for (const theme of ['light', 'dark']) {
    await screen(`${name}-${theme}`, { user, width: 1440, theme }, async (page) => {
      await page.goto(`${BASE}${path}`);
      await shot(page, `${name}-${theme}`);
    });
  }
}

// Phones: housekeeper, maintenance supervisor (sees every open order; the seeded technician has none assigned), the command center; light and dark; Turkish for one pair.
const phones = [
  { user: 'housekeeper@aurora.test', path: '/housekeeping/my-tasks', name: 'my-tasks' },
  { user: 'maintenance@aurora.test', path: '/maintenance/work-orders', name: 'work-orders' },
  { user: 'manager@aurora.test', path: '/command-center', name: 'command-center' },
];
for (const { user, path, name } of phones) {
  for (const theme of ['light', 'dark']) {
    await screen(`${name}-${theme}-360`, { user, width: 360, theme }, async (page) => {
      await page.goto(`${BASE}${path}`);
      await shot(page, `${name}-${theme}-360`);
      if (name === 'work-orders') {
        // The supervisor starts on "Mine"; the seeded orders are not assigned yet.
        await page.getByRole('button', { name: 'All open' }).click();
        await shot(page, `work-orders-all-${theme}-360`);
        await page.locator('a[href*="/maintenance/work-orders/"]').first().click({ timeout: 10_000 });
        await shot(page, `work-order-detail-${theme}-360`);
      }
    });
  }
}
for (const theme of ['light', 'dark']) {
  await screen(
    `my-tasks-tr-${theme}-360`,
    { user: 'housekeeper@aurora.test', width: 360, theme, lang: 'tr' },
    async (page) => {
      await page.goto(`${BASE}/housekeeping/my-tasks`);
      await shot(page, `my-tasks-tr-${theme}-360`);
    },
  );
}
await screen(
  'command-center-tr-light',
  { user: 'manager@aurora.test', width: 1440, theme: 'light', lang: 'tr' },
  async (page) => {
    await page.goto(`${BASE}/command-center`);
    await shot(page, 'command-center-tr-light');
  },
);

// States: a load error with the offline banner.
for (const width of [1440, 360]) {
  const name = `state-error-offline-light${width === 360 ? '-360' : ''}`;
  await screen(name, { user: 'housekeeper@aurora.test', width, theme: 'light' }, async (page, context) => {
    await page.route('**/api/housekeeping/**', (route) =>
      route.fulfill({ status: 503, contentType: 'application/problem+json', body: '{"status":503}' }),
    );
    await page.goto(`${BASE}/housekeeping/my-tasks`);
    await page.waitForTimeout(1500);
    await context.setOffline(true);
    // The header indicator follows once the live connection notices it is gone.
    await page.locator('hos-connection-status:not([data-status="connected"])').waitFor({ timeout: 30_000 });
    await shot(page, name);
  });
}

// Demo shell: desktop with three panels, phone with tabs; light and dark; then the isolation playground.
for (const width of [1440, 360]) {
  for (const theme of ['light', 'dark']) {
    const name = `demo-shell-${theme}${width === 360 ? '-360' : ''}`;
    await screen(name, { width, theme }, async (page) => {
      await page.goto(`${BASE}/demo`);
      await page.getByRole('button', { name: 'Start the demo' }).click();
      await page.getByTestId('demo-expiry').waitFor({ timeout: 30_000 });
      await page.waitForTimeout(12_000);
      await shot(page, name);
      if (width === 1440 && theme === 'light') {
        await page.goto(`${BASE}/demo/isolation`);
        await page.waitForTimeout(3000);
        await page.getByRole('button', { name: 'Run the query' }).click();
        await shot(page, 'isolation-playground-light', { full: true });
      }
    });
  }
}
// v0.2 (task 3.12): the demo hotel living through a Hotel Day Simulator scenario at 60×, in the preset that shows it —
// the kitchen, the runner and the F&B report during room service; the request queue, the housekeeper and the timeline
// on a busy morning. Light and dark, desktop.
const living = [
  { preset: 'Room service', scenario: 'room-service-evening', name: 'demo-room-service', wait: 26_000 },
  { preset: 'Guest requests', scenario: 'busy-morning', name: 'demo-guest-requests', wait: 32_000 },
];
for (const { preset, scenario, name, wait } of living) {
  await screen(`${name}-light`, { width: 1440, theme: 'light' }, async (page) => {
    await page.goto(`${BASE}/demo`);
    await page.getByRole('button', { name: 'Start the demo' }).click();
    await page.getByTestId('demo-expiry').waitFor({ timeout: 30_000 });
    await page.getByRole('button', { name: preset, exact: true }).click();
    const simulator = page.getByTestId('demo-simulator');
    await simulator.getByRole('combobox').selectOption(scenario);
    await simulator.getByRole('group', { name: 'Speed' }).getByRole('button', { name: '60×' }).click();
    await simulator.getByRole('button', { name: 'Play' }).click();
    await page.waitForTimeout(wait);
    await simulator.getByRole('button', { name: 'Pause' }).click();
    await page.waitForTimeout(3000);
    await shot(page, `${name}-light`);
    await page.evaluate(() => (document.documentElement.dataset.theme = 'dark'));
    for (const frame of page.frames()) {
      await frame.evaluate(() => (document.documentElement.dataset.theme = 'dark')).catch(() => undefined);
    }
    await page.waitForTimeout(500);
    await shot(page, `${name}-dark`);
  });
}

// v0.2 screens with seeded data: the room-service menu and the SLA and routing settings; light and dark.
const v02Pages = [
  { user: 'fb.manager@aurora.test', path: '/dining/menu', name: 'dining-menu' },
  { user: 'manager@aurora.test', path: '/settings/requests', name: 'settings-requests' },
  { user: 'manager@aurora.test', path: '/settings/rooms', name: 'settings-rooms' },
];
for (const { user, path, name } of v02Pages) {
  for (const theme of ['light', 'dark']) {
    await screen(`${name}-${theme}`, { user, width: 1440, theme }, async (page) => {
      await page.goto(`${BASE}${path}`);
      await page.getByRole('heading', { level: 1 }).waitFor();
      await page.waitForTimeout(1500);
      await shot(page, `${name}-${theme}`);
    });
  }
}

// The landing page at the site root (task 2.13), for the design review: light and dark (it follows the system), at 1440
// and 360 px, the whole page. No sign-in; the video stays on its poster (preload="none").
for (const width of [1440, 360]) {
  for (const theme of ['light', 'dark']) {
    const name = `landing-${theme}${width === 360 ? '-360' : ''}`;
    await screen(name, { width, theme }, async (page) => {
      await page.goto(`${BASE}/`);
      await page.getByRole('heading', { level: 1 }).waitFor();
      // Lazy images load once scrolled to: scroll through the page first.
      await page.evaluate(async () => {
        for (let y = 0; y < document.body.scrollHeight; y += 600) {
          window.scrollTo(0, y);
          await new Promise((resolve) => setTimeout(resolve, 120));
        }
        window.scrollTo(0, 0);
      });
      await page.waitForFunction(() => [...document.images].every((image) => image.complete && image.naturalWidth > 0));
      await shot(page, name, { full: true });
    });
  }
}

// Night audit (landing page, task 2.13), last on purpose: running it moves the template hotel to the next business
// date, which would change every screen above. The completed wizard is shot in light, then in dark on the same page
// (a second run the same night would only say the day is not over yet).
await screen('night-audit', { user: 'frontoffice@aurora.test', width: 1440, theme: 'light' }, async (page) => {
  await page.goto(`${BASE}/night-audit`);
  await page.getByRole('button', { name: 'Run night audit' }).click();
  await page.getByTestId('audit-completed').waitFor({ timeout: 60_000 });
  await shot(page, 'night-audit-light');
  await page.evaluate(() => (document.documentElement.dataset.theme = 'dark'));
  await shot(page, 'night-audit-dark');
});

await browser.close();
if (failures.length) {
  console.error(`${failures.length} screen(s) failed: ${failures.join(', ')}`);
  process.exit(1);
}
