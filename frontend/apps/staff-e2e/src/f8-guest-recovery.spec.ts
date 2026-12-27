import { Browser, Page, request as playwrightRequest } from '@playwright/test';
import { expectNoSeriousA11yViolations } from './support/axe';
import { expect, test } from './support/fixtures';
import { Sandbox, sandboxSession, signInToSandbox } from './support/sandbox';

/**
 * F-8 Guest recovery (apps-pages-and-flows.md §4, task 4.7; S4, S5): a guest reports that the air conditioning does not
 * work, then again — "still not working, this is terrible" — and nobody acts within the 30-minute SLA. The signals (a
 * repeat request, unhappy words, the SLA breach, the escalation) pass the hotel's risk threshold: one recovery case opens,
 * the general manager is told, sees why, logs a complimentary dessert and a folio credit within the correction limit,
 * and resolves the case.
 *
 * The SLA has to pass, so the flow runs in a demo sandbox whose clock the Hotel Day Simulator runs at 60× (ADR-0032),
 * like F-7; the scenario acts only on its own guests, never on the demo guest this test uses.
 */
test('F-8 a repeated complaint past its SLA opens one recovery case; the GM logs a gesture and a credit and resolves it', async ({
  browser,
  page,
  baseURL,
  sandbox,
}, testInfo) => {
  test.setTimeout(300_000);
  const base = baseURL ?? '';
  const manager = await sandboxSession(base, sandbox, 'Manager');
  const { url, roomNumber } = await demo<{ url: string; roomNumber: string }>(base, sandbox, 'POST', '/guest-access');

  // The guest reports the broken AC twice.
  const guest = await guestPhone(browser, url);
  await guest.getByTestId('guest-requests-link').click();
  await report(guest, 'The air conditioning is not working.');
  await report(guest, 'Still not working, this is terrible.');

  // Half an hour passes in the hotel (60×): the first request breaches its SLA and escalates.
  await demo(base, sandbox, 'POST', '', { scenario: 'room-service-evening', speed: 60 });

  // The recovery scan opens one case for the room; the GM sees it at the top of the list.
  await signInToSandbox(page, manager);
  await page.goto('/recovery');
  await expect(page.getByRole('heading', { name: 'Guest recovery', level: 1 })).toBeVisible();
  const listed = page.locator(`[data-room="${roomNumber}"]`);
  await expect(async () => {
    await page.reload();
    await expect(listed).toBeVisible({ timeout: 5_000 });
  }).toPass({ timeout: 150_000, intervals: [5_000] });
  await demo(base, sandbox, 'DELETE', '');
  await expect(listed).toHaveCount(1);
  await expect(listed).toContainText('Repeat request');
  await expect(listed).toContainText('Unhappy words');
  await expectNoSeriousA11yViolations(page, testInfo, 'Guest recovery cases');

  // The GM was told (notification center).
  await page.goto('/notifications');
  await expect(page.getByTestId('notification-center')).toContainText(`Room ${roomNumber}: a guest's stay is at risk`, {
    timeout: 15_000,
  });

  // The case: why, then a complimentary dessert and a credit within the limit.
  await page.goto('/recovery');
  await listed.click();
  const recoveryCase = page.getByTestId('recovery-case');
  await expect(recoveryCase).toHaveAttribute('data-status', 'Open');
  await expect(page.getByTestId('recovery-signals')).toContainText('Missed response time');
  await page.getByTestId('recovery-text').fill('Complimentary dessert sent to the room.');
  await page.getByTestId('recovery-gesture').click();
  await expect(page.locator('[data-kind="Gesture"]')).toContainText('Complimentary dessert');
  await page.getByTestId('recovery-text').fill('Sorry for the warm night.');
  await page.getByTestId('recovery-amount').fill('20');
  await page.getByTestId('recovery-credit').click();
  await expect(page.locator('[data-kind="Credit"]')).toHaveAttribute('data-status', 'Granted');
  // The "Saved." message fades in and out; check the page once it is gone.
  await expect(page.locator('.mdc-snackbar__label')).toHaveCount(0, { timeout: 15_000 });
  await expectNoSeriousA11yViolations(page, testInfo, 'Guest recovery case');

  // Resolved.
  await page.getByTestId('recovery-resolution').fill('The guest thanked us; the AC was fixed in the evening.');
  await page.getByTestId('recovery-resolve').click();
  await expect(recoveryCase).toHaveAttribute('data-status', 'Resolved', { timeout: 15_000 });

  await guest.context().close();
  await manager.api.dispose();
});

async function report(guest: Page, text: string): Promise<void> {
  await guest.locator('[data-category="MaintenanceIssue"]').check();
  await guest.locator('#request-text').fill(text);
  await guest.getByTestId('send-request').click();
  await expect(guest.locator('[data-request]').filter({ hasText: text })).toBeVisible({ timeout: 15_000 });
}

/** A visitor's call to the sandbox's demo endpoints (`/api/demo/sandboxes/{id}…`, demo token). */
async function demo<T = unknown>(
  baseURL: string,
  sandbox: Sandbox,
  method: 'POST' | 'DELETE',
  path: string,
  data?: unknown,
): Promise<T> {
  const anonymous = await playwrightRequest.newContext({ baseURL });
  const target = path.startsWith('/guest') ? path : `/simulation${path}`;
  const response = await anonymous.fetch(`/api/demo/sandboxes/${sandbox.id}${target}`, {
    method,
    headers: { 'X-Demo-Token': sandbox.token },
    data,
  });
  expect(response.ok(), await response.text()).toBeTruthy();
  const body = (await response.json()) as T;
  await anonymous.dispose();
  return body;
}

async function guestPhone(browser: Browser, link: string): Promise<Page> {
  const context = await browser.newContext({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true });
  const guest = await context.newPage();
  await guest.goto(link);
  await expect(guest.getByTestId('guest-room')).toBeVisible();
  return guest;
}
