import { expect, FrameLocator, Page, test } from '@playwright/test';

/**
 * F-11 Demo first visit (apps-pages-and-flows.md §4, tasks 2.9–2.11): the visitor opens the live demo from the sign-in
 * page, gets an own hotel in a couple of seconds, sees the "Check-out → Housekeeping" preset with three people signed
 * in as their roles, follows the guided tour, switches roles (permissions really change), tries the other preset,
 * resets the hotel and visits the Tenant Isolation Playground: the other hotel's reservation is not found, SQL without a
 * tenant context sees no row, and the CI numbers of the isolation suite are shown.
 */
const panel = (page: Page, role: string): FrameLocator =>
  page.locator(`section[data-demo-role="${role}"] iframe`).contentFrame();

async function startDemo(page: Page): Promise<void> {
  await page.goto('/login');
  await page.getByRole('link', { name: 'Open the live demo' }).click();
  await expect(page.getByRole('heading', { name: 'Explore a live hotel', level: 1 })).toBeVisible();
  const started = Date.now();
  await page.getByRole('button', { name: 'Start the demo' }).click();
  await expect(page.getByTestId('demo-expiry')).toContainText(/resets in \d h \d+ min/, { timeout: 20_000 });
  test
    .info()
    .annotations.push({ type: 'demo start', description: `shell shown ${Date.now() - started} ms after the click` });
}

test('F-11 a visitor starts the demo, follows the tour, switches roles and resets the hotel', async ({ page }) => {
  test.setTimeout(120_000);
  await startDemo(page);

  // The guided tour opens on the first visit: next, back, then skip; it stays closed afterwards.
  const tour = page.getByTestId('demo-tour');
  await expect(tour).toContainText('Step 1 of 7');
  await tour.getByRole('button', { name: 'Next' }).click();
  await expect(tour).toContainText('Three people, one hotel');
  await tour.getByRole('button', { name: 'Back' }).click();
  await expect(tour).toContainText('Welcome to your hotel');
  await tour.getByRole('button', { name: 'Skip tour' }).click();
  await expect(tour).toBeHidden();

  // Preset "Check-out → Housekeeping": three panels, each signed in with its own role through the real role switch.
  await expect(page.getByRole('button', { name: 'Check-out → Housekeeping' })).toHaveAttribute('aria-pressed', 'true');
  await expect(panel(page, 'Receptionist').getByRole('heading', { name: 'Front Desk', level: 1 })).toBeVisible({
    timeout: 20_000,
  });
  await expect(panel(page, 'Housekeeper').getByRole('heading', { name: 'My tasks', level: 1 })).toBeVisible({
    timeout: 20_000,
  });
  await expect(panel(page, 'Manager').getByRole('heading', { name: 'Room Board', level: 1 })).toBeVisible({
    timeout: 20_000,
  });

  // The role bar: a housekeeper's menu has no reservations, a receptionist's has (real permissions, ADR-0007).
  await page.getByRole('group', { name: 'Sign in as' }).getByRole('button', { name: 'Housekeeper' }).click();
  const housekeeper = panel(page, 'Housekeeper');
  await expect(housekeeper.getByRole('heading', { name: 'My tasks', level: 1 })).toBeVisible({ timeout: 20_000 });
  await expect(housekeeper.getByRole('link', { name: 'Reservations' })).toHaveCount(0);
  await page.getByRole('group', { name: 'Sign in as' }).getByRole('button', { name: 'Receptionist' }).click();
  await expect(panel(page, 'Receptionist').getByRole('link', { name: 'Reservations' })).toBeVisible({
    timeout: 20_000,
  });
  // The front office manager closes the day: the night audit is theirs (the receptionist's menu has no such entry).
  await page.getByRole('group', { name: 'Sign in as' }).getByRole('button', { name: 'Front office manager' }).click();
  await expect(panel(page, 'FrontOfficeManager').getByRole('heading', { name: 'Night Audit', level: 1 })).toBeVisible({
    timeout: 20_000,
  });

  // Preset "Out-of-order conflict".
  await page.getByRole('button', { name: 'Out-of-order conflict' }).click();
  await expect(panel(page, 'Manager').getByRole('heading', { name: 'Out of order & service', level: 1 })).toBeVisible({
    timeout: 20_000,
  });
  await expect(panel(page, 'Technician').getByRole('heading', { name: 'Work orders', level: 1 })).toBeVisible({
    timeout: 20_000,
  });

  // Reset: a fresh hotel (a new sandbox), the panels sign in again.
  const before = await page.evaluate(() => JSON.parse(localStorage.getItem('hos.demo.sandbox') ?? '{}').id as string);
  await page.getByRole('button', { name: 'Reset now' }).click();
  await page.getByRole('button', { name: 'Reset', exact: true }).click();
  await expect
    .poll(() => page.evaluate(() => JSON.parse(localStorage.getItem('hos.demo.sandbox') ?? '{}').id as string), {
      timeout: 20_000,
    })
    .toMatch(new RegExp(`^(?!${before}$)[0-9a-f-]{36}$`));
  await expect(panel(page, 'Manager').getByRole('heading', { name: 'Out of order & service', level: 1 })).toBeVisible({
    timeout: 20_000,
  });

  // Tenant Isolation Playground: Aurora and Harbor side by side, each with its own figures.
  await page.getByRole('link', { name: 'Isolation playground' }).click();
  await expect(page.getByRole('heading', { name: 'Tenant Isolation Playground', level: 1 })).toBeVisible();
  const aurora = page.locator('article[data-hotel="Hotel"]');
  const harbor = page.locator('article[data-hotel="Sibling"]');
  await expect(aurora).toContainText('Aurora Hotels');
  await expect(harbor).toContainText('Harbor City Hotel');
  await expect(aurora.getByTestId('count-rooms')).toHaveText('42', { timeout: 15_000 });
  await expect(harbor.getByTestId('count-rooms')).toHaveText('24', { timeout: 15_000 });

  // Aurora's receptionist asks for a Harbor reservation: 404; Harbor's own receptionist gets 200.
  await page.getByRole('button', { name: 'Fetch a Harbor City Hotel reservation' }).click();
  await expect(page.getByTestId('attempt-response')).toContainText('404');
  await expect(page.getByTestId('attempt-response')).not.toContainText('traceId');
  await expect(page.getByRole('status').filter({ hasText: 'Not found' })).toContainText('gets 200');

  // SQL without a tenant context: 0 rows; in the visitor's hotel: rows.
  await page.getByRole('button', { name: 'Run the query' }).click();
  await expect(page.getByTestId('sql-result')).toContainText('as hos_app, read-only');
  await expect(page.getByTestId('sql-summary')).toContainText(/: 0 rows without a tenant, [1-9]\d* in your hotel/);

  // The numbers CI verified on the last push.
  await expect(page.getByTestId('ci-summary')).toContainText(/\d+ checks across \d+ endpoints, 0 leaks/);
});

test('on a phone the demo shows one panel at a time with tabs', async ({ browser }) => {
  test.setTimeout(90_000);
  const phone = await browser.newContext({ viewport: { width: 360, height: 800 }, hasTouch: true, isMobile: true });
  const page = await phone.newPage();
  await page.addInitScript(() => localStorage.setItem('hos.demo.tourDone', 'true'));
  await startDemo(page);

  const tabs = page.getByRole('navigation', { name: 'Demo panels' });
  await expect(page.locator('section[data-demo-role]:visible')).toHaveCount(1);
  await expect(tabs.getByRole('button', { name: 'Receptionist' })).toHaveAttribute('aria-pressed', 'true');
  await tabs.getByRole('button', { name: 'Housekeeper' }).tap();
  await expect(page.locator('section[data-demo-role="Housekeeper"]')).toBeVisible();
  await expect(page.locator('section[data-demo-role]:visible')).toHaveCount(1);
  await expect(panel(page, 'Housekeeper').getByRole('heading', { name: 'My tasks', level: 1 })).toBeVisible({
    timeout: 20_000,
  });
  await phone.close();
});
