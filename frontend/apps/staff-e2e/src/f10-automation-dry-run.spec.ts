import { Browser, Page, request as playwrightRequest } from '@playwright/test';
import { expectNoSeriousA11yViolations } from './support/axe';
import { expect, test } from './support/fixtures';
import { Sandbox, sandboxSession, signInToSandbox } from './support/sandbox';

/**
 * F-10 Automation with dry-run (apps-pages-and-flows.md §4, tasks 5.3–5.5; ADR-0035): the general manager opens the
 * template "second request of the same kind → priority high", tests it on the last 30 days (nothing is carried out),
 * switches it on and saves it. The demo guest asks for towels twice: the second request becomes high priority through the
 * rule, the front office is told with the rule's name, and the run is in the automation history.
 */
test('F-10 a template tested on the last 30 days, switched on, raises the second request and tells the front office', async ({
  browser,
  page,
  baseURL,
  sandbox,
}, testInfo) => {
  test.setTimeout(240_000);
  const base = baseURL ?? '';
  const manager = await sandboxSession(base, sandbox, 'Manager');
  await signInToSandbox(page, manager);

  // The template opens in the builder, switched off.
  await page.goto('/automations');
  await expect(page.getByRole('heading', { name: 'Automations', level: 1 })).toBeVisible();
  const template = page
    .getByTestId('automation-templates')
    .locator('li')
    .filter({ hasText: 'Second request of the same kind' });
  await template.getByRole('link', { name: 'Use this template' }).click();
  await expect(page.getByRole('heading', { name: 'New rule', level: 1 })).toBeVisible();
  await expect(page.getByTestId('automation-builder')).toBeVisible();
  await expectNoSeriousA11yViolations(page, testInfo, 'Automation builder');

  // A test on the last 30 days: a report, nothing carried out.
  await page.getByTestId('dry-run-button').click();
  const report = page.getByTestId('dry-run');
  await expect(report).toContainText('This is only a test: nothing was carried out.', { timeout: 30_000 });
  await expect(report).toContainText('Facts looked up when the rule runs are taken as they are today.');
  await expectNoSeriousA11yViolations(page, testInfo, 'Automation dry-run');

  // Switched on and saved: the rule acts as the general manager.
  await page.getByLabel('Switched on').check();
  await page.getByRole('button', { name: 'Save' }).click();
  await expect(page).toHaveURL(/\/automations\/[0-9a-f-]{36}$/, { timeout: 15_000 });
  await expect(page.getByText(/Acts as .* · version 1/)).toBeVisible();

  // The notification center is open while the demo guest asks for towels twice.
  await page.goto('/notifications');
  await expect(page.getByRole('heading', { name: 'Notifications', level: 1 })).toBeVisible();
  const { url, roomNumber } = await demo<{ url: string; roomNumber: string }>(base, sandbox, '/guest-access');
  const guest = await guestPhone(browser, url);
  await guest.getByTestId('guest-requests-link').click();
  await ask(guest, 'Two more towels, please.');
  await ask(guest, 'Still waiting for the towels.');

  // The front office (the general manager holds stays.check-in) is told, with the rule's name and the room. The center
  // is open before the rule runs and shows the notification as it arrives, like the bell.
  await expect(page.getByTestId('notification-center')).toContainText(
    `Second request of the same kind → priority high (room ${roomNumber}): Repeated guest request: please check on the guest.`,
    { timeout: 60_000 },
  );

  // The run is in the history; one action done, one telling the team.
  await page.goto('/automations/executions');
  const runs = page.getByTestId('automation-executions');
  await expect(runs).toContainText('Second request of the same kind → priority high');
  await expect(runs).toContainText('done');
  await expectNoSeriousA11yViolations(page, testInfo, 'Automation history');

  await guest.context().close();
  await manager.api.dispose();
});

async function ask(guest: Page, text: string): Promise<void> {
  await guest.locator('[data-category="Towels"]').check();
  await guest.locator('#request-text').fill(text);
  await guest.getByTestId('send-request').click();
  await expect(guest.locator('[data-request]').filter({ hasText: text })).toBeVisible({ timeout: 15_000 });
}

/** The sandbox's demo guest link (`/api/demo/sandboxes/{id}/guest-access`, demo token). */
async function demo<T = unknown>(baseURL: string, sandbox: Sandbox, path: string): Promise<T> {
  const anonymous = await playwrightRequest.newContext({ baseURL });
  const response = await anonymous.fetch(`/api/demo/sandboxes/${sandbox.id}${path}`, {
    method: 'POST',
    headers: { 'X-Demo-Token': sandbox.token },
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
