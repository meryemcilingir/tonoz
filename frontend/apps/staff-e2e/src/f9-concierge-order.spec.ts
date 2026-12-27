import { expectNoSeriousA11yViolations } from './support/axe';
import { expect, test } from './support/fixtures';
import { apiSession, guestLink, signIn, uniqueName, users, walkIn } from './support/staff';

/** Room-service staff of the dev seed (task 3.4). */
const kitchen = { email: 'kitchen@aurora.test', password: 'Aurora-Demo-2026!' } as const;

/**
 * F-9 AI concierge order (apps-pages-and-flows.md §4, tasks 4.1–4.8): the guest opens the concierge, sees the opt-in card
 * first (nothing chosen, nothing sent), allows AI assistance, asks for "a club sandwich and two colas" — a card shows the
 * hotel's own prices, the total and the room; typing "yes" changes nothing; only the tap on Confirm sends the order: the
 * kitchen display shows it live and the concierge replies with the total and when the kitchen confirms it. The simulated
 * provider plays the concierge (the chat says so). The guest sits in the test's own room.
 */
test('F-9 concierge order: opt-in, server-priced card, confirm, kitchen display, reply with the accept time', async ({
  browser,
  page,
  baseURL,
  ownRooms,
}, testInfo) => {
  test.setTimeout(150_000);
  const room = (await ownRooms(1)).room(0);
  const desk = await apiSession(baseURL ?? '', users.receptionist);
  const stayId = await walkIn(desk, room.roomId, uniqueName('Chatter'));

  await signIn(page, kitchen);
  await page.goto('/kitchen');
  await expect(page.getByRole('heading', { name: 'Kitchen display', level: 1 })).toBeVisible();

  const phone = await browser.newContext({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true });
  const guest = await phone.newPage();
  await guest.goto(await guestLink(desk, stayId));
  await expect(guest.getByTestId('guest-room')).toBeVisible();
  await guest.getByTestId('guest-concierge-link').click();

  // A13: the opt-in card first; "No thanks" keeps "write to reception".
  const consent = guest.getByTestId('concierge-consent');
  await expect(consent).toContainText('processed by an AI service');
  await expect(guest.getByTestId('concierge-write-to-reception')).toBeVisible();
  await expectNoSeriousA11yViolations(guest, testInfo, 'Concierge opt-in card (phone)');
  await guest.getByTestId('concierge-allow').click();
  await expect(consent).toBeHidden();
  await expect(guest.getByTestId('concierge-simulated')).toBeVisible();

  // The order is a card with the server's prices; nothing reaches the kitchen yet.
  await guest.getByTestId('concierge-input').fill('Can I get a club sandwich and two colas, please?');
  await guest.getByTestId('concierge-send').click();
  const card = guest.locator('[data-proposal="place_room_service_order"]').last();
  await expect(card).toBeVisible({ timeout: 20_000 });
  await expect(card.getByTestId('concierge-total')).toHaveText(/EUR\s21\.50/);
  await expect(card).toContainText(`room ${room.number}`);
  await expect(card).toHaveAttribute('data-status', 'Proposed');
  await expectNoSeriousA11yViolations(guest, testInfo, 'Concierge chat with an order card (phone)');

  // "yes" in the chat is only a message (A3).
  await guest.getByTestId('concierge-input').fill('yes');
  await guest.getByTestId('concierge-send').click();
  await expect(guest.locator('[data-role="Assistant"]').last()).toContainText('tap Confirm', { timeout: 20_000 });
  await expect(page.locator(`[data-ticket-room="${room.number}"]`)).toHaveCount(0);

  // Only the tap on Confirm sends it: live on the kitchen display, the reply with the total and the accept time.
  await card.getByTestId('concierge-confirm').click();
  await expect(card).toHaveAttribute('data-status', 'Executed', { timeout: 20_000 });
  // One ticket per station: the sandwich in the kitchen, the colas at the bar.
  const tickets = page.locator('[data-column="new"]').locator(`[data-ticket-room="${room.number}"]`);
  await expect(tickets.filter({ hasText: 'Club sandwich' })).toBeVisible({ timeout: 15_000 });
  await expect(tickets.filter({ hasText: 'Cola' })).toBeVisible();
  await expect(guest.getByTestId('concierge-messages')).toContainText('21.50 EUR');
  await expect(guest.getByTestId('concierge-messages')).toContainText('within 15 minutes');

  await phone.close();
  await desk.dispose();
});
