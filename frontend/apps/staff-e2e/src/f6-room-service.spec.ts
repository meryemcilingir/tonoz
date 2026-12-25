import { Page } from '@playwright/test';
import { expect, test } from './support/fixtures';
import { apiSession, guestLink, signIn, uniqueName, users, walkIn } from './support/staff';

/** Room-service staff of the dev seed (task 3.4): kitchen display and runner. */
const kitchen = { email: 'kitchen@aurora.test', password: 'Aurora-Demo-2026!' } as const;
const runner = { email: 'runner@aurora.test', password: 'Aurora-Demo-2026!' } as const;

/**
 * F-6 Room service (apps-pages-and-flows.md §4, task 3.4): the guest orders from the phone — the menu marks the dish with
 * their recorded allergen and asks first — the kitchen display shows the ticket live with the allergy in full and no
 * name, the kitchen accepts, prepares and marks it ready, the runner picks it up and delivers it, the guest's page
 * follows without a reload, and the charge lands on the folio (D3). The soup is not stocked, so repeated runs never sell
 * it out; the guest sits in the test's own room.
 */
test('F-6 room service: guest order with allergy warning, live kitchen ticket, runner delivery, folio charge', async ({
  browser,
  page,
  baseURL,
  ownRooms,
}) => {
  test.setTimeout(150_000);
  const room = (await ownRooms(1)).room(0);
  const desk = await apiSession(baseURL ?? '', users.receptionist);
  const lastName = uniqueName('Diner');
  const stayId = await walkIn(desk, room.roomId, lastName);
  const stay = (await (await desk.get(`/api/stays/${stayId}`)).json()) as { reservationId: string };
  const guestProfile = (await (await desk.get(`/api/guests/by-reservation/${stay.reservationId}`)).json()) as {
    id: string;
  };
  const allergy = await desk.post(`/api/guests/${guestProfile.id}/preferences`, {
    data: { category: 'Allergy', allergyTag: 'Food', allergen: 'Celery', value: 'Celery — severe' },
  });
  expect(allergy.status(), await allergy.text()).toBe(201);

  // The kitchen display is open on the big screen before the order arrives.
  await signIn(page, kitchen);
  await page.goto('/kitchen');
  await expect(page.getByRole('heading', { name: 'Kitchen display', level: 1 })).toBeVisible();

  // The guest orders the lentil soup (celery): marked, and confirmed before it is sent.
  const phone = await browser.newContext({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true });
  const guest = await phone.newPage();
  await guest.goto(await guestLink(desk, stayId));
  await expect(guest.getByTestId('guest-room')).toBeVisible();
  await guest.getByTestId('guest-room-service-link').click();
  await expect(guest.getByTestId('allergy-notice')).toContainText('Please tell our staff before ordering');
  const soup = guest.locator('[data-menu-item]').filter({ hasText: 'Red lentil soup' });
  await expect(soup.getByTestId('item-allergy-warning')).toContainText('celery');
  await soup.getByTestId('add-item').click();
  await guest.getByTestId('place-order').click();
  await expect(guest.getByTestId('allergy-confirm')).toContainText('Red lentil soup');
  await guest.getByTestId('order-anyway').click();
  const mine = guest.locator('[data-order]').first();
  await expect(mine.getByTestId('order-status')).toHaveText('Sent to the kitchen');
  await guest.evaluate(() => ((window as unknown as { __notReloaded: boolean }).__notReloaded = true));

  // Live on the kitchen display, with the allergy in full and the room — never the guest's name.
  const ticket = page.locator('[data-column="new"]').locator(`[data-ticket-room="${room.number}"]`);
  await expect(ticket).toBeVisible({ timeout: 15_000 });
  await expect(ticket.getByTestId('ticket-allergies')).toContainText('Celery — severe');
  await expect(ticket.getByTestId('accept-by')).toBeVisible();
  await expect(ticket).not.toContainText(lastName);

  await ticket.locator('[data-action="accept"]').click();
  await expect(mine.getByTestId('order-status')).toHaveText('Accepted', { timeout: 15_000 });
  await ticket.locator('[data-action="start"]').click();
  const preparing = page.locator('[data-column="preparing"]').locator(`[data-ticket-room="${room.number}"]`);
  await preparing.locator('[data-action="ready"]').click();
  await expect(page.locator('[data-column="ready"]').locator(`[data-ticket-room="${room.number}"]`)).toBeVisible();

  // The runner, on their phone: picked up, delivered — the allergy travels with the order.
  const runnerPhone = await browser.newContext({
    viewport: { width: 360, height: 800 },
    hasTouch: true,
    isMobile: true,
  });
  const runnerPage = await runnerPhone.newPage();
  await signIn(runnerPage, runner);
  await runnerPage.goto('/runner');
  const card = runnerPage.locator(`[data-order-room="${room.number}"]`);
  await expect(card.getByTestId('ticket-allergies')).toContainText('Celery — severe');
  await tap(runnerPage, `Pick up the order for room ${room.number}`);
  await expect(mine.getByTestId('order-status')).toHaveText('On its way', { timeout: 15_000 });
  await tap(runnerPage, `Order for room ${room.number} delivered`);

  // The guest's page follows without a reload; the folio carries the charge (D3).
  await expect(mine.getByTestId('order-status')).toHaveText('Delivered', { timeout: 15_000 });
  expect(await guest.evaluate(() => (window as unknown as { __notReloaded?: boolean }).__notReloaded)).toBe(true);
  await expect
    .poll(
      async () => {
        const folio = (await (await desk.get(`/api/folios?stayId=${stayId}`)).json()) as {
          entries: { category: string }[];
        };
        return folio.entries.filter((entry) => entry.category === 'FoodAndBeverage').length;
      },
      { timeout: 15_000, message: 'the room-service charge is on the folio' },
    )
    .toBe(1);

  await phone.close();
  await runnerPhone.close();
  await desk.dispose();
});

async function tap(phone: Page, name: string): Promise<void> {
  const button = phone.getByRole('button', { name });
  await expect(button).toBeEnabled();
  const box = await button.boundingBox();
  expect(box?.height ?? 0).toBeGreaterThanOrEqual(44);
  await button.tap();
}
