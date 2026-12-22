import { expect, test } from '@playwright/test';
import { signIn, users } from './support/staff';

/**
 * Polish pass (task 2.12): states other than "data is here" speak to the hotel user — a list that cannot be loaded
 * says so and offers a retry (instead of loading forever or looking empty), a record that cannot be loaded is not
 * reported as missing, a lost connection is announced, the phone header fits 360 px, and the Turkish screens show no
 * untranslated text.
 */
test('a list that cannot be loaded says so, and Retry loads it', async ({ page }) => {
  await signIn(page, users.receptionist);
  await page.route('**/api/reservations?**', (route) =>
    route.fulfill({ status: 503, contentType: 'application/problem+json', body: '{"status":503}' }),
  );

  await page.goto('/reservations');
  await expect(page.getByRole('alert')).toContainText('Reservations could not be loaded.');

  await page.unroute('**/api/reservations?**');
  await page.getByTestId('load-error-retry').click();
  await expect(page.getByRole('alert')).toBeHidden();
  await expect(page.getByRole('table')).toBeVisible();
});

test('a reservation that cannot be loaded is not reported as missing', async ({ page }) => {
  await signIn(page, users.receptionist);
  const unknown = '/reservations/0193c000-0000-7000-8000-00000000ffff';

  await page.goto(unknown);
  await expect(page.getByRole('heading', { name: 'Reservation not found' })).toBeVisible();

  await page.route('**/api/reservations/*', (route) =>
    route.fulfill({ status: 503, contentType: 'application/problem+json', body: '{"status":503}' }),
  );
  await page.goto(unknown);
  await expect(page.getByRole('alert')).toContainText('The reservation could not be loaded.');
  await expect(page.getByRole('heading', { name: 'Reservation not found' })).toHaveCount(0);
});

test('without a connection a banner says that the screen may be out of date', async ({ page, context }) => {
  await signIn(page, users.housekeeper);
  await page.goto('/housekeeping/my-tasks');
  await expect(page.getByRole('status').filter({ hasText: 'Live' }).first()).toBeAttached();
  await expect(page.getByTestId('connection-lost')).toHaveCount(0);

  await context.setOffline(true);
  await expect(page.getByTestId('connection-lost')).toContainText('You are offline');

  await context.setOffline(false);
  await expect(page.getByTestId('connection-lost')).toHaveCount(0);
  await expect(page.getByRole('status').filter({ hasText: 'Live' }).first()).toBeAttached({ timeout: 20_000 });
});

test.describe('on a 360 px phone', () => {
  test.use({ viewport: { width: 360, height: 800 } });

  test('the header fits and the theme is switched from the account menu', async ({ page }) => {
    await signIn(page, users.housekeeper);
    await page.goto('/housekeeping/my-tasks');
    await expect(page.getByRole('heading', { name: 'My tasks', level: 1 })).toBeVisible();
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);

    const before = await page.locator('html').getAttribute('data-theme');
    await page.getByRole('button', { name: /Account menu/ }).click();
    await page
      .getByRole('menuitem', { name: before === 'dark' ? 'Switch to light theme' : 'Switch to dark theme' })
      .click();
    await expect(page.locator('html')).toHaveAttribute('data-theme', before === 'dark' ? 'light' : 'dark');
  });
});

test('the Turkish screens show no untranslated text', async ({ page }) => {
  test.setTimeout(90_000);
  await signIn(page, users.frontOffice);
  await page.getByRole('button', { name: /Account menu/ }).click();
  await page.getByRole('menuitemradio', { name: 'Türkçe' }).click();
  await expect(page.locator('html')).toHaveAttribute('lang', 'tr');

  // A missing translation shows its key (e.g. "frontDesk.arrivals.title"); English UI words would come from code.
  const untranslated = /\b[a-z]+[A-Za-z]*\.[a-z][A-Za-z]*\.[A-Za-z.]+\b/;
  const english = /\b(Loading|Retry|could not be loaded|Sign in|Sign out|Front Desk|Room Board|Command Center)\b/;
  for (const [path, heading] of [
    ['/command-center', 'Komuta Merkezi'],
    ['/room-board', 'Oda Panosu'],
    ['/ops-timeline', 'Operasyon Akışı'],
    ['/front-desk', 'Ön Büro'],
    ['/availability', 'Müsaitlik'],
    ['/reservations', 'Rezervasyonlar'],
    ['/reservations/new', 'Yeni rezervasyon'],
    ['/night-audit', 'Gece Denetimi'],
  ]) {
    await page.goto(path);
    await expect(page.getByRole('heading', { name: heading, level: 1 })).toBeVisible();
    await expect(page.getByRole('status').filter({ hasText: 'Canlı' }).first()).toBeAttached();
    const text = await page.locator('body').innerText();
    expect(text, path).not.toMatch(untranslated);
    expect(text, path).not.toMatch(english);
  }
});
