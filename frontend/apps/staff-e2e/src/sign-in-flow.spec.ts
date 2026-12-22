import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { workspaceRoot } from '@nx/devkit';
import { expect, test } from '@playwright/test';
import { PRODUCT_NAME } from '@hos/shared/util';

/**
 * Sign-in flows against the real stack (API, PostgreSQL with RLS, SignalR through the same-origin proxy). Users come
 * from scripts/seed/dev-seed.sql: the receptionist works only at Aurora Boutique Hotel (the template hotel with 42
 * rooms) and lands there directly; the owner works at organisation level and picks a property.
 */
const receptionist = { email: 'reception@aurora.test', password: 'Aurora-Demo-2026!' };
const owner = { email: 'owner@aurora.test', password: 'Aurora-Demo-2026!' };

test('receptionist signs in straight into the Command Center of the hotel and signs out', async ({ page }) => {
  await page.goto('/command-center');
  await expect(page).toHaveURL(/\/login/);

  await page.getByLabel('Email').fill(receptionist.email);
  await page.getByLabel('Password').fill(receptionist.password);
  await page.getByRole('button', { name: 'Sign in' }).click();

  // One property assignment: no picker, the session already has the hotel.
  await expect(page).toHaveURL(/\/command-center$/);
  await expect(page.getByRole('heading', { name: 'Command Center', level: 1 })).toBeVisible();
  await expect(page.getByTestId('current-context')).toHaveText('Aurora Boutique Hotel');
  await expect(page.getByTestId('current-user')).toHaveText('Ada Reception');
  // The header shows the business date and the time in the hotel's time zone (FrontDesk, Europe/Istanbul).
  await expect(page.getByTestId('business-date')).toHaveText(/^\d{1,2} [A-Z][a-z]{2} \d{4}$/);
  await expect(page.getByTestId('time-zone')).toHaveText('Europe/Istanbul');
  await expect(page.getByTestId('property-time')).toHaveText(/^\d{2}:\d{2}$/);
  // The SignalR connection through the proxy is up.
  await expect(page.getByRole('status').filter({ hasText: 'Live' })).toBeVisible();
  // The whole hotel is on the rack.
  await expect(page.locator('hos-room-cell')).toHaveCount(42);

  // A reload keeps the session: the access token was only in memory, the refresh cookie restores it.
  await page.reload();
  await expect(page.getByTestId('current-context')).toHaveText('Aurora Boutique Hotel');

  // Sign-out lives in the account menu of the header.
  await page.getByRole('button', { name: 'Account menu' }).click();
  await page.getByRole('menuitem', { name: 'Sign out' }).click();
  await expect(page).toHaveURL(/\/login/);

  // The refresh cookie is gone: a protected URL leads back to the login page.
  await page.goto('/command-center');
  await expect(page).toHaveURL(/\/login/);
});

test('owner starts at organisation level and picks the hotel in the property picker', async ({ page }) => {
  await page.goto('/login');
  await page.getByLabel('Email').fill(owner.email);
  await page.getByLabel('Password').fill(owner.password);
  await page.getByRole('button', { name: 'Sign in' }).click();

  // Organisation-level role: the session starts at the tenant; live operations need a hotel.
  await expect(page).toHaveURL(/\/command-center$/);
  await expect(page.getByTestId('current-context')).toHaveText('Aurora Hotels');
  await expect(page.getByRole('navigation').getByRole('link', { name: 'Room Board' })).toHaveCount(0);
  await page.getByRole('link', { name: 'Choose a hotel' }).click();

  // The picker lists the organisation and both properties, with names.
  await expect(page).toHaveURL(/\/select-property$/);
  await expect(page.getByRole('heading', { name: 'Aurora Hotels' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Aurora Bodrum' })).toBeVisible();
  await page.getByRole('button', { name: 'Aurora Boutique Hotel' }).click();

  await expect(page).toHaveURL(/\/command-center$/);
  await expect(page.getByTestId('current-context')).toHaveText('Aurora Boutique Hotel');
  await expect(page.locator('hos-room-cell')).toHaveCount(42);
});

test('wrong password shows the error and stays on the login page', async ({ page }) => {
  await page.goto('/login');
  await page.getByLabel('Email').fill(receptionist.email);
  await page.getByLabel('Password').fill('not-the-password');
  await page.getByRole('button', { name: 'Sign in' }).click();

  await expect(page.getByRole('alert')).toHaveText('Email or password is incorrect.');
  await expect(page).toHaveURL(/\/login/);
});

test('language switches to Turkish at runtime', async ({ page }) => {
  await page.goto('/login');
  await page.getByRole('button', { name: 'Türkçe' }).click();

  await expect(page.getByRole('button', { name: 'Giriş yap' })).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('lang', 'tr');
});

test('theme switches to dark at runtime and is remembered after a reload', async ({ page }) => {
  await page.emulateMedia({ colorScheme: 'light' });
  await page.goto('/login');
  const html = page.locator('html');
  await expect(html).toHaveAttribute('data-theme', 'light');
  const lightBackground = await page.evaluate(() => getComputedStyle(document.documentElement).backgroundColor);

  await page.getByRole('button', { name: 'Switch to dark theme' }).click();

  await expect(html).toHaveAttribute('data-theme', 'dark');
  // The design tokens switched: the page background is the dark --color-bg (#0F1114).
  await expect
    .poll(() => page.evaluate(() => getComputedStyle(document.documentElement).backgroundColor))
    .toBe('rgb(15, 17, 20)');
  expect(lightBackground).not.toBe('rgb(15, 17, 20)');

  await page.reload();
  await expect(html).toHaveAttribute('data-theme', 'dark');
  await expect(page.getByRole('button', { name: 'Switch to light theme' })).toBeVisible();
});

test('every public and signed-in page carries the product name Tonoz, never a retired or internal name', async ({
  page,
}) => {
  // ADR-0019: Tonoz (PRODUCT_NAME, its single source) is what users see. HospitalityOS stays internal, and the names
  // dropped earlier (bold in the ADR's History section, read from there) must not come back.
  expect(PRODUCT_NAME).toBe('Tonoz');
  const forbidden = [/Hospitality ?OS/i, ...retiredProductNames().map((name) => new RegExp(name, 'i'))];
  expect(forbidden.length).toBeGreaterThanOrEqual(3);
  const checkBrand = async () => {
    await expect(page).toHaveTitle(new RegExp(PRODUCT_NAME));
    await expect(page.getByText(PRODUCT_NAME, { exact: true }).first()).toBeVisible();
    const text = await page.locator('body').innerText();
    const title = await page.title();
    for (const name of forbidden) {
      expect(text).not.toMatch(name);
      expect(title).not.toMatch(name);
    }
  };

  // As the hosted demo answers (environment Demo), so the permanent demo notice is on every page and checked too.
  await page.route('**/api/deployment', (route) => route.fulfill({ json: { demo: true } }));

  await page.goto('/login');
  await expect(page.getByTestId('demo-notice')).toBeVisible();
  await checkBrand();
  await page.goto('/demo');
  await expect(page.getByTestId('demo-notice')).toBeVisible();
  await checkBrand();

  await page.goto('/login');
  await page.getByLabel('Email').fill(receptionist.email);
  await page.getByLabel('Password').fill(receptionist.password);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'Command Center', level: 1 })).toBeVisible();
  await expect(page.getByTestId('demo-notice')).toBeVisible();
  await checkBrand();
  // An unknown address inside the app (the "error page") leads back to a branded page.
  await page.goto('/no-such-page');
  await expect(page.getByRole('heading', { name: 'Command Center', level: 1 })).toBeVisible();
  await checkBrand();
});

/** The product names dropped earlier: the bold names in the History section of ADR-0019 (their only mention). */
function retiredProductNames(): string[] {
  const adr = readFileSync(
    join(workspaceRoot, '..', 'docs', 'adr', '0019-product-name-vs-internal-code-name.md'),
    'utf8',
  );
  const history = adr.slice(adr.indexOf('## History'));
  const names = [...new Set([...history.matchAll(/\*\*([^*]+)\*\*/g)].map((match) => match[1]))];
  expect(names.length, 'ADR-0019 History lists the retired names in bold').toBeGreaterThanOrEqual(2);
  return names;
}
