import { expect, Page, test } from '@playwright/test';
import { A11Y_THEMES, A11Y_VIEWPORTS, A11yTheme, expectNoSeriousA11yViolations } from './support/axe';

/**
 * Accessibility gate (definition-of-done.md): every staff screen is checked with axe-core in light and dark theme, at
 * 1440 px and 360 px. A violation of impact "serious" or "critical" fails the run (and with it CI). New screens add
 * themselves to the list below.
 */
const receptionist = { email: 'reception@aurora.test', password: 'Aurora-Demo-2026!' };
const owner = { email: 'owner@aurora.test', password: 'Aurora-Demo-2026!' };
const frontOffice = { email: 'frontoffice@aurora.test', password: 'Aurora-Demo-2026!' };
const hkSupervisor = { email: 'hk.supervisor@aurora.test', password: 'Aurora-Demo-2026!' };
const housekeeper = { email: 'housekeeper@aurora.test', password: 'Aurora-Demo-2026!' };
const maintenance = { email: 'maintenance@aurora.test', password: 'Aurora-Demo-2026!' };
const manager = { email: 'manager@aurora.test', password: 'Aurora-Demo-2026!' };
const kitchen = { email: 'kitchen@aurora.test', password: 'Aurora-Demo-2026!' };
const runner = { email: 'runner@aurora.test', password: 'Aurora-Demo-2026!' };

async function signIn(page: Page, user: { email: string; password: string }): Promise<void> {
  await page.getByLabel('Email').fill(user.email);
  await page.getByLabel('Password').fill(user.password);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page).toHaveURL(/\/command-center$/);
}

/** Opens a page of the signed-in shell and waits until it shows data (not a loading state). */
async function openPage(page: Page, path: string, heading: string): Promise<void> {
  await page.goto(path);
  await expect(page.getByRole('heading', { name: heading, level: 1 })).toBeVisible();
  await expect(page.getByRole('status').filter({ hasText: 'Live' }).first()).toBeAttached();
}

for (const viewport of A11Y_VIEWPORTS) {
  for (const theme of A11Y_THEMES) {
    test.describe(`${theme} theme, ${viewport.name} px`, () => {
      test.use({ viewport: viewport.size });

      test.beforeEach(async ({ page }) => {
        // No stored choice in a fresh context: the theme follows the system preference. Reduced motion keeps
        // transitions from being caught half-way (contrast of a fading element).
        await page.emulateMedia({ colorScheme: theme, reducedMotion: 'reduce' });
      });

      test('demo screens have no serious accessibility violations', async ({ page }, testInfo) => {
        test.setTimeout(90_000);
        const check = (label: string) =>
          expectNoSeriousA11yViolations(page, testInfo, `${label} (${theme}, ${viewport.name})`);

        await page.goto('/demo');
        await expect(page.getByRole('button', { name: 'Start the demo' })).toBeVisible();
        await check('Demo start');

        await page.getByRole('button', { name: 'Start the demo' }).click();
        await expect(page.getByTestId('demo-tour')).toBeVisible({ timeout: 20_000 });
        await expect(
          page.locator('section[data-demo-role] iframe').first().contentFrame().getByRole('heading', { level: 1 }),
        ).toBeVisible({
          timeout: 20_000,
        });
        await check('Demo shell with tour');

        await page.getByRole('button', { name: 'Skip tour' }).click();
        await page.getByRole('link', { name: 'Isolation playground' }).click();
        await expect(page.locator('article[data-hotel="Sibling"]').getByTestId('count-rooms')).toBeVisible({
          timeout: 15_000,
        });
        await page.getByRole('button', { name: 'Run the query' }).click();
        await expect(page.getByTestId('sql-summary')).toBeVisible();
        await check('Tenant Isolation Playground');
      });

      test('front office screens have no serious accessibility violations', async ({ page }, testInfo) => {
        const check = (label: string) =>
          expectNoSeriousA11yViolations(page, testInfo, `${label} (${theme}, ${viewport.name})`);

        await page.goto('/login');
        await expect(page.locator('html')).toHaveAttribute('data-theme', theme satisfies A11yTheme);
        await expect(page.getByRole('button', { name: 'Sign in' })).toBeVisible();
        await check('Login');

        await signIn(page, receptionist);
        await openPage(page, '/command-center', 'Command Center');
        await expect(page.locator('hos-room-cell').first()).toBeVisible();
        await check('Command Center');

        await openPage(page, '/room-board', 'Room Board');
        await expect(page.getByTestId('board-count')).toBeVisible();
        await check('Room Board');

        await page.locator('hos-room-cell button').first().click();
        await expect(page.getByRole('dialog')).toBeVisible();
        await check('Room Board, room panel');
        await page.keyboard.press('Escape');
        await expect(page.getByRole('dialog')).toBeHidden();

        await openPage(page, '/ops-timeline', 'Ops Timeline');
        await check('Ops Timeline');
      });

      test('front desk screens have no serious accessibility violations', async ({ page }, testInfo) => {
        const check = (label: string) =>
          expectNoSeriousA11yViolations(page, testInfo, `${label} (${theme}, ${viewport.name})`);
        await page.goto('/login');
        // The front office manager sees every front desk page, the night audit included (it is not run here).
        await signIn(page, frontOffice);

        await openPage(page, '/front-desk', 'Front Desk');
        await expect(page.getByTestId('front-desk-counts')).toBeVisible();
        await check('Front Desk');

        await page.getByRole('button', { name: 'Walk-in' }).click();
        await expect(page.getByRole('dialog')).toBeVisible();
        await check('Walk-in dialog');
        await page.keyboard.press('Escape');
        await expect(page.getByRole('dialog')).toBeHidden();

        await page.getByTestId('arrivals').getByRole('link').first().click();
        await expect(page.getByTestId('reservation-status')).toBeVisible();
        await check('Reservation detail');

        await openPage(page, '/front-desk', 'Front Desk');
        await page.getByTestId('in-house').getByRole('link').first().click();
        await expect(page.getByTestId('folio-balance')).toBeVisible();
        await check('Stay and folio');

        await openPage(page, '/availability', 'Availability');
        await expect(page.getByTestId('availability-grid')).toBeVisible();
        await check('Availability');

        await openPage(page, '/reservations', 'Reservations');
        await check('Reservations');

        await openPage(page, '/reservations/new', 'New reservation');
        await page.getByRole('button', { name: 'Search availability' }).click();
        await expect(page.locator('fieldset[data-room-type]').first()).toBeVisible();
        await check('New reservation, room and rate');

        await openPage(page, '/night-audit', 'Night Audit');
        await check('Night audit');
      });

      test('housekeeping and maintenance screens have no serious accessibility violations', async ({
        page,
      }, testInfo) => {
        const check = (label: string) =>
          expectNoSeriousA11yViolations(page, testInfo, `${label} (${theme}, ${viewport.name})`);

        await page.goto('/login');
        await signIn(page, housekeeper);
        await openPage(page, '/housekeeping/my-tasks', 'My tasks');
        await check('My tasks');
        await page.getByTestId('notification-bell').click();
        await expect(page.getByRole('menu')).toBeVisible();
        await check('Notification panel');
        await page.keyboard.press('Escape');
        await page.context().clearCookies();

        await page.goto('/login');
        await signIn(page, hkSupervisor);
        await openPage(page, '/housekeeping/tasks', 'Tasks & inspection');
        await check('Housekeeping tasks');
        await page.context().clearCookies();

        await page.goto('/login');
        await signIn(page, maintenance);
        await openPage(page, '/maintenance/work-orders', 'Work orders');
        await check('Work orders');
        await page.getByRole('button', { name: 'Report a problem' }).click();
        await expect(page.getByRole('dialog')).toBeVisible();
        await check('Report a problem dialog');
        await page.keyboard.press('Escape');
        await openPage(page, '/maintenance/rooms', 'Out of order & service');
        await check('Out of order & service');
        await page.getByRole('button', { name: 'Block a room' }).click();
        await expect(page.getByRole('dialog')).toBeVisible();
        await check('Block a room dialog');
      });

      test('guest experience screens (v0.2) have no serious accessibility violations', async ({ page }, testInfo) => {
        test.setTimeout(150_000);
        const check = (label: string) =>
          expectNoSeriousA11yViolations(page, testInfo, `${label} (${theme}, ${viewport.name})`);

        await page.goto('/login');
        await signIn(page, manager);
        for (const [path, heading] of [
          ['/guest-requests', 'Guest requests'],
          ['/guests', 'Guests'],
          ['/handovers', 'Shift handover'],
          ['/notifications', 'Notifications'],
          ['/dining/report', 'F&B report'],
          ['/dining/menu', 'Menu'],
          ['/dining/stock', 'Stock'],
          ['/dining/losses', 'Losses'],
          ['/settings/requests', 'SLA & routing'],
          ['/settings/rooms', 'Rooms & QR cards'],
        ] as const) {
          await openPage(page, path, heading);
          await check(heading);
        }
        // The new-card dialog asks first (the old card would stop working): checked, then cancelled.
        await page.getByRole('button', { name: 'New QR card' }).first().click();
        await expect(page.getByRole('dialog')).toBeVisible();
        await check('New QR card dialog');
        await page.getByRole('button', { name: 'Cancel' }).click();
        await page.context().clearCookies();

        await page.goto('/login');
        await signIn(page, kitchen);
        await openPage(page, '/kitchen', 'Kitchen display');
        await check('Kitchen display');
        await page.context().clearCookies();

        await page.goto('/login');
        await signIn(page, runner);
        await openPage(page, '/runner', 'Runner');
        await check('Runner');
      });

      test('concierge screens (v0.3) have no serious accessibility violations', async ({ page }, testInfo) => {
        test.setTimeout(120_000);
        await page.goto('/login');
        await signIn(page, manager);
        for (const [path, heading] of [
          ['/concierge/log', 'Concierge log'],
          ['/concierge/knowledge', 'Concierge knowledge'],
          ['/concierge/settings', 'Concierge settings'],
          ['/concierge/approvals', 'Chat orders to approve'],
        ] as const) {
          await openPage(page, path, heading);
          await expectNoSeriousA11yViolations(page, testInfo, `${heading} (${theme}, ${viewport.name})`);
        }
      });

      // The navigation is a drawer only on narrow screens.
      if (viewport.size.width < 1024) {
        test('the mobile navigation drawer has no serious accessibility violations', async ({ page }, testInfo) => {
          await page.goto('/login');
          await signIn(page, receptionist);
          await openPage(page, '/command-center', 'Command Center');
          await page.getByRole('button', { name: 'Open navigation' }).click();
          await expect(page.getByRole('navigation', { name: 'Main navigation' })).toBeVisible();
          await expectNoSeriousA11yViolations(page, testInfo, `Navigation drawer (${theme}, ${viewport.name})`);
        });
      }

      test('load error and offline banner have no serious accessibility violations', async ({
        page,
        context,
      }, testInfo) => {
        await page.goto('/login');
        await signIn(page, receptionist);
        await page.route('**/api/reservations?**', (route) =>
          route.fulfill({ status: 503, contentType: 'application/problem+json', body: '{"status":503}' }),
        );
        await openPage(page, '/reservations', 'Reservations');
        await expect(page.getByRole('alert')).toBeVisible();
        await context.setOffline(true);
        await expect(page.getByTestId('connection-lost')).toBeVisible();
        await expectNoSeriousA11yViolations(page, testInfo, `Load error, offline (${theme}, ${viewport.name})`);
        await context.setOffline(false);
      });

      test('property picker has no serious accessibility violations', async ({ page }, testInfo) => {
        await page.goto('/login');
        await signIn(page, owner);
        await page.goto('/select-property');
        await expect(page.getByRole('button', { name: 'Aurora Boutique Hotel' })).toBeVisible();
        await expectNoSeriousA11yViolations(page, testInfo, `Property picker (${theme}, ${viewport.name})`);
      });
    });
  }
}
