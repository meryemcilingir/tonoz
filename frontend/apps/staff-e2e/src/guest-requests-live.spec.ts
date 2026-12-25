import { Browser, Page } from '@playwright/test';
import { expect, test } from './support/fixtures';
import { apiSession, guestLink, signIn, uniqueName, users, walkIn } from './support/staff';

/**
 * Task 3.3 end to end, across both apps: a guest's request appears live in the staff queue with its SLA countdown and
 * the guest's page follows the staff's work without a reload; Do Not Disturb reaches the housekeeper's phone live (H4).
 * The guest sits in the test's own room (ownRooms), so the suite's order does not matter (e2e-shuffled.yml).
 */
test('guest request: live in the staff queue with its SLA, resolved there, the guest sees it done without reloading', async ({
  browser,
  page,
  baseURL,
  ownRooms,
}) => {
  test.setTimeout(120_000);
  const room = (await ownRooms(1)).room(0);
  const desk = await apiSession(baseURL ?? '', users.receptionist);
  const stayId = await walkIn(desk, room.roomId, uniqueName('Asking'));

  // Reception has the queue open before anything happens.
  await signIn(page, users.receptionist);
  await page.goto('/guest-requests');
  await expect(page.getByRole('heading', { name: 'Guest requests', level: 1 })).toBeVisible();

  // The guest, on their phone: Requests → "Something else" (routed to the front desk, S6) with a text of their own.
  const guest = await guestPhone(browser, await guestLink(desk, stayId));
  await guest.getByTestId('guest-requests-link').click();
  await expect(guest.getByRole('heading', { name: 'Requests', level: 1 })).toBeVisible();
  const text = `An extra blanket please ${uniqueName('')}`;
  await guest.locator('[data-category="Other"]').check();
  await guest.getByLabel('Please describe it').fill(text);
  await guest.getByTestId('send-request').click();
  await expect(guest.getByRole('status').filter({ hasText: /sent/i })).toBeVisible();
  const mine = guest.locator('[data-request]').filter({ hasText: text });
  await expect(mine.getByTestId('request-status')).toHaveText('Received');

  // Staff: the request arrives without a reload, in the room, with the SLA countdown (Other: 30 minutes, S1).
  const queued = page
    .getByRole('region', { name: /Open requests/ })
    .locator('[data-request]')
    .filter({ hasText: text });
  await expect(queued).toBeVisible({ timeout: 15_000 });
  await expect(queued).toContainText(room.number);
  await expect(queued).toContainText(/due in (29|30) min/);

  // Staff starts and resolves it; the guest's page follows live, it is never reloaded.
  await guest.evaluate(() => ((window as unknown as { __notReloaded: boolean }).__notReloaded = true));
  await queued.locator('[data-action="start"]').click();
  await expect(mine.getByTestId('request-status')).toHaveText('In progress', { timeout: 15_000 });
  await queued.locator('[data-action="complete"]').click();
  await expect(
    page
      .getByRole('region', { name: /Finished/ })
      .locator('[data-request]')
      .filter({ hasText: text }),
  ).toBeVisible();
  await expect(mine.getByTestId('request-status')).toHaveText('Done', { timeout: 15_000 });
  expect(await guest.evaluate(() => (window as unknown as { __notReloaded?: boolean }).__notReloaded)).toBe(true);

  await guest.context().close();
  await desk.dispose();
});

test('Do Not Disturb: the housekeeper working in the room sees the badge on their phone live (H4)', async ({
  browser,
  baseURL,
  ownRooms,
}) => {
  test.setTimeout(120_000);
  const room = (await ownRooms(1)).room(0);
  const desk = await apiSession(baseURL ?? '', users.receptionist);
  const stayId = await walkIn(desk, room.roomId, uniqueName('Resting'));

  // The housekeeper's phone, open on "My tasks".
  const phone = await browser.newContext({ viewport: { width: 360, height: 800 }, hasTouch: true, isMobile: true });
  const housekeeper = await phone.newPage();
  await signIn(housekeeper, users.housekeeper);
  await housekeeper.goto('/housekeeping/my-tasks');
  await expect(housekeeper.getByRole('status').filter({ hasText: 'Live' })).toBeAttached();

  // The guest asks for towels: a request task for the room on the phone; the housekeeper takes and starts it.
  const guest = await guestPhone(browser, await guestLink(desk, stayId));
  await guest.getByTestId('guest-requests-link').click();
  await guest.locator('[data-category="Towels"]').check();
  await guest.getByTestId('send-request').click();
  await expect(guest.getByRole('status').filter({ hasText: /sent/i })).toBeVisible();

  const card = housekeeper.locator(`[data-task-room="${room.number}"]`);
  await expect(card).toBeVisible({ timeout: 15_000 });
  await tap(housekeeper, `Take room ${room.number}`);
  // The list reloads after each step: the next button belongs to the card in its new section.
  await expect(
    housekeeper.getByRole('region', { name: /Assigned to me/ }).locator(`[data-task-room="${room.number}"]`),
  ).toBeVisible({ timeout: 10_000 });
  await tap(housekeeper, `Start room ${room.number}`);
  const working = housekeeper.getByRole('region', { name: /In progress/ }).locator(`[data-task-room="${room.number}"]`);
  await expect(working).toBeVisible({ timeout: 10_000 });
  await expect(working.getByTestId('task-dnd')).toHaveCount(0);

  // The guest switches on Do Not Disturb; the started task is not interrupted, the phone shows DND without a reload.
  await housekeeper.evaluate(() => ((window as unknown as { __notReloaded: boolean }).__notReloaded = true));
  await guest.getByRole('link', { name: 'Home' }).click();
  await guest.locator('[data-privacy="DoNotDisturb"]').check();
  await expect(guest.locator('[data-privacy="DoNotDisturb"]')).toBeChecked();
  await expect(working.getByTestId('task-dnd')).toContainText('Do not disturb', { timeout: 15_000 });
  expect(await housekeeper.evaluate(() => (window as unknown as { __notReloaded?: boolean }).__notReloaded)).toBe(true);

  // Switched off again, the badge goes away just as live.
  await guest.locator('[data-privacy="None"]').check();
  await expect(working.getByTestId('task-dnd')).toHaveCount(0, { timeout: 15_000 });

  await guest.context().close();
  await phone.close();
  await desk.dispose();
});

/** Taps a step button once it is enabled (the phone disables the buttons while a step is saved). */
async function tap(phone: Page, name: string): Promise<void> {
  const button = phone.getByRole('button', { name });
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
