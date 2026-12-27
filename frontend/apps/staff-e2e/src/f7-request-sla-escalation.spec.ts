import { APIRequestContext, Browser, Locator, Page, request as playwrightRequest } from '@playwright/test';
import { expect, test } from './support/fixtures';
import { Sandbox, sandboxSession, signInToSandbox } from './support/sandbox';

/** The guest's words and the simulated provider's English for them (its phrase book, ADR-0030). */
const RUSSIAN = 'Кондиционер не работает.';
const ENGLISH = 'The air conditioning is not working.';
/** A work order shows the guest's words in the hotel's language once Maintenance has the translation (task 4.10). */
const EITHER = new RegExp(`${escape(RUSSIAN)}|${escape(ENGLISH)}`);

/**
 * F-7 Request with SLA and escalation (apps-pages-and-flows.md §4, task 3.13): a Russian guest who allowed AI processing
 * reports that the air conditioning does not work → maintenance reads it in the hotel's language (simulated translation,
 * the original one click away) → a work order is opened → nobody acts within the 30-minute SLA → the request escalates
 * to the maintenance supervisor (queue and notification, S3) → the supervisor assigns the technician, who completes the
 * work order on the phone → the guest's page shows the request done, without a reload.
 *
 * The SLA has to pass, so the flow runs in a hotel of its own — a demo sandbox — whose clock the Hotel Day Simulator
 * runs at 60× (ADR-0032): the "Room service evening" scenario drives the clock and acts only on its own guests, never
 * on the demo guest (the first in-house stay) this test uses. The run is stopped once the escalation is seen.
 */
test('F-7 a Russian guest reports a broken AC: translated for maintenance, escalated past its SLA, fixed, resolved', async ({
  browser,
  page,
  baseURL,
  sandbox,
}) => {
  test.setTimeout(240_000);
  const base = baseURL ?? '';
  const supervisor = await sandboxSession(base, sandbox, 'MaintenanceSupervisor');
  const technician = await sandboxSession(base, sandbox, 'Technician');
  const { url, roomNumber } = await demo<{ url: string; roomNumber: string }>(base, sandbox, 'POST', '/guest-access');

  // The guest's phone, in Russian; AI processing allowed on the privacy page (A8: no consent, no translation).
  const guest = await guestPhone(browser, url);
  await guest.getByTestId('guest-language').selectOption('ru');
  await expect(guest.getByTestId('guest-requests-link')).toContainText('Запросы');
  await guest.locator('a[href$="/privacy"]').click();
  const ai = guest.locator('[data-consent="AiProcessing"]');
  await ai.check();
  // Saved: the box is enabled again once the server has answered, and stays checked.
  await expect(ai).toBeEnabled();
  await expect(ai).toBeChecked();

  // "Something is broken", in the guest's own words.
  await guest.locator('a[href="/"]').click();
  await guest.getByTestId('guest-requests-link').click();
  await guest.locator('[data-category="MaintenanceIssue"]').check();
  await guest.locator('#request-text').fill(RUSSIAN);
  await guest.getByTestId('send-request').click();
  const mine = guest.locator('[data-request]').filter({ hasText: RUSSIAN });
  await expect(mine.getByTestId('request-status')).toHaveText('Получен', { timeout: 15_000 });
  await guest.evaluate(() => ((window as unknown as { __notReloaded: boolean }).__notReloaded = true));

  // The maintenance supervisor's queue: the request in English with the 30-minute SLA (S1), the Russian one click away.
  await signInToSandbox(page, supervisor);
  await page.goto('/guest-requests');
  await expect(page.getByRole('heading', { name: 'Guest requests', level: 1 })).toBeVisible();
  const queued = page
    .getByRole('region', { name: /Open requests/ })
    .locator('[data-request]')
    .filter({ hasText: roomNumber });
  await expect(queued).toBeVisible({ timeout: 15_000 });
  await expect(queued.getByTestId('request-translation')).toHaveText(ENGLISH, { timeout: 30_000 });
  await expect(queued).toContainText(/due in (29|30) min/);
  await queued.getByTestId('request-text-toggle').click();
  await expect(queued.getByTestId('request-original')).toHaveText(RUSSIAN);
  await queued.getByTestId('request-text-toggle').click();
  await expect(queued.getByTestId('request-escalated')).toHaveCount(0);

  // A work order is opened for it (routed to maintenance, M-module consumer), still unassigned.
  await expect
    .poll(async () => (await workOrderFor(supervisor.api, RUSSIAN))?.status, {
      timeout: 15_000,
      message: 'a work order is opened for the guest request',
    })
    .toBe('Open');

  // Half an hour passes in the hotel: the simulator runs its clock at 60× (30 s real time), nobody acts on the request.
  await demo(base, sandbox, 'POST', '', { scenario: 'room-service-evening', speed: 60 });
  await expect(queued.getByTestId('request-escalated')).toContainText(/Escalated · level [12]/, { timeout: 120_000 });
  await demo(base, sandbox, 'DELETE', '');

  // The escalation reached the maintenance supervisor (workorders.assign holders), in the notification center.
  await page.goto('/notifications');
  await expect(page.getByTestId('notification-center')).toContainText(
    `Guest request in room ${roomNumber} is overdue (level 1)`,
    { timeout: 15_000 },
  );

  // The supervisor sends the technician.
  await page.goto('/maintenance/work-orders');
  await page.getByRole('button', { name: 'All open' }).click();
  const order = page.locator('[data-work-order]').filter({ hasText: EITHER });
  // Task 4.10: the work order shows the technician the translation, not the Russian.
  await expect(order).toContainText(ENGLISH, { timeout: 15_000 });
  await order.getByRole('combobox', { name: 'Technician' }).click();
  await page.getByRole('option', { name: technician.session.user.displayName }).click();
  await expect(order).toHaveAttribute('data-status', 'Assigned', { timeout: 15_000 });

  // The technician, on the phone: start, complete.
  const phone = await browser.newContext({ viewport: { width: 360, height: 800 }, hasTouch: true, isMobile: true });
  const technicianPage = await phone.newPage();
  await signInToSandbox(technicianPage, technician);
  await technicianPage.goto('/maintenance/work-orders');
  const assigned = technicianPage.locator('[data-work-order]').filter({ hasText: EITHER });
  await tap(assigned, 'Start work');
  await expect(assigned).toHaveAttribute('data-status', 'InProgress', { timeout: 15_000 });
  await tap(assigned, 'Work is done');
  await expect(technicianPage.locator('[data-work-order]').filter({ hasText: EITHER })).toHaveCount(0, {
    timeout: 15_000,
  });

  // The guest's page shows the request done — live, never reloaded.
  await expect(mine.getByTestId('request-status')).toHaveText('Выполнен', { timeout: 20_000 });
  expect(await guest.evaluate(() => (window as unknown as { __notReloaded?: boolean }).__notReloaded)).toBe(true);

  await guest.context().close();
  await phone.close();
  await supervisor.api.dispose();
  await technician.api.dispose();
});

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

async function workOrderFor(api: APIRequestContext, description: string): Promise<{ status: string } | undefined> {
  const orders = (await (await api.get('/api/work-orders')).json()) as { description: string; status: string }[];
  return orders.find((order) => order.description === description);
}

/** Taps a work order's step button once it is enabled, as a technician's thumb would. */
async function tap(card: Locator, name: string): Promise<void> {
  const button = card.getByRole('button', { name });
  await expect(button).toBeEnabled();
  await button.tap();
}

/** The guest's own phone, signed in through the check-in QR link, on the guest home. */
async function guestPhone(browser: Browser, link: string): Promise<Page> {
  const context = await browser.newContext({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true });
  const guest = await context.newPage();
  await guest.goto(link);
  await expect(guest.getByTestId('guest-room')).toBeVisible();
  return guest;
}

function escape(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}
