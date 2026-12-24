import { Page } from '@playwright/test';
import { expect, test } from './support/fixtures';
import { addDays, apiSession, idempotencyHeaders, signIn, uniqueName, users } from './support/staff';

/**
 * F-1 Booking to check-in (apps-pages-and-flows.md §4): the receptionist searches availability, books BAR for two
 * nights from today, assigns a room, checks the guest in; the folio is opened (event) and the board shows the room
 * occupied. The check-in ends with the guest's QR code (task 3.1), which opens by itself. The guest books a room type
 * of the test's own (ownRooms) and leaves again at the end.
 */
test('F-1 a receptionist books, assigns a room and checks the guest in', async ({ page, baseURL, ownRooms }) => {
  const lastName = uniqueName('Flow');
  const own = await ownRooms(1);
  await signIn(page, users.receptionist);

  // Search availability: today (the business date) for two nights.
  await page.getByRole('navigation').getByRole('link', { name: 'Front Desk' }).click();
  await expect(page.getByRole('heading', { name: 'Front Desk', level: 1 })).toBeVisible();
  await page.getByRole('link', { name: 'New reservation' }).click();
  const arrival = await page.getByLabel('Arrival', { exact: true }).inputValue();
  await page.getByLabel('Departure', { exact: true }).fill(addDays(arrival, 2));
  await page.getByRole('button', { name: 'Search availability' }).click();

  // The room type with a clean vacant room right now, at the best available rate.
  const bookable = page.locator(`fieldset[data-room-type="${own.code}"]`);
  await expect(bookable).toContainText('left');
  await bookable.getByRole('button', { name: /^BAR/ }).click();

  await page.getByLabel('First name').fill('Fiona');
  await page.getByLabel('Last name').fill(lastName);
  await page.getByLabel('Expected arrival').fill('15:30');
  await page.getByRole('button', { name: 'Continue' }).click();
  await expect(page.getByTestId('wizard-total')).toBeVisible();
  await page.getByRole('button', { name: 'Book' }).click();

  // Reservation detail: confirmed, no room yet → assign the first suggested room.
  await expect(page.getByRole('heading', { name: `Fiona ${lastName}`, level: 1 })).toBeVisible();
  await expect(page.getByTestId('reservation-status')).toHaveText('Confirmed');
  await expect(page.getByTestId('reservation-eta')).toHaveText('15:30');
  await page.getByRole('button', { name: 'Assign room' }).click();
  // Today's arrival: rooms the guest can enter now are listed first.
  const suggestion = page.locator('button[data-room][data-vacant="true"]').first();
  const room = own.room(0).number;
  await expect(suggestion).toHaveAttribute('data-room', room);
  await suggestion.click();
  await expect(page.getByTestId('line-room')).toContainText(`Room ${room}`);

  // Check-in; a room that is not clean yet asks for the documented override (F1).
  await page.getByRole('button', { name: 'Check in' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('button', { name: 'Check in' }).click();
  await confirmOverrideIfAsked(page);

  // The last step of the check-in: the QR for the guest's phone opens by itself, shown as an image only.
  const qrDialog = page.getByRole('dialog', { name: 'Guest app QR code' });
  await expect(qrDialog.getByTestId('guest-qr')).toHaveAttribute('src', /^data:image\/svg\+xml/);
  await expect(qrDialog).not.toContainText('#t=');
  await qrDialog.getByRole('button', { name: 'Close' }).click();
  await expect(page.getByRole('dialog')).toBeHidden();
  await expect(page.getByTestId('reservation-status')).toHaveText('In house');

  // The stay has a folio (opened by Billing from the check-in event) and the board shows the room occupied.
  await page.getByRole('link', { name: 'Open stay' }).click();
  await expect(page.getByTestId('stay-status')).toHaveText('In house');
  const stayId = new URL(page.url()).pathname.replace('/stays/', '');
  await expect(page.getByText('No entries yet. Room charges are posted by the night audit.')).toBeVisible({
    timeout: 10_000,
  });

  // The stay shows the QR again on request (a new link, which ends the one shown at check-in).
  await page.getByRole('button', { name: 'Guest QR' }).click();
  const qr = page.getByRole('dialog').getByTestId('guest-qr');
  await expect(qr).toBeVisible();
  await expect(qr).toHaveAttribute('src', /^data:image\/svg\+xml/);
  await expect(page.getByRole('dialog')).not.toContainText('#t=');
  await page.getByRole('dialog').getByRole('button', { name: 'Close' }).click();
  await expect(page.getByRole('dialog')).toBeHidden();

  await page.getByRole('navigation').getByRole('link', { name: 'Room Board' }).click();
  await expect(page.locator(`hos-room-cell button[data-room="${room}"]`)).toHaveAttribute('data-occupancy', 'Occupied');

  // The guest leaves again, so the stay list does not grow with every run.
  const api = await apiSession(baseURL ?? '');
  const checkOut = await api.post(`/api/stays/${stayId}/check-out`, { headers: idempotencyHeaders() });
  expect(checkOut.ok(), await checkOut.text()).toBeTruthy();
  await api.dispose();
});

/**
 * The suggested room may still be waiting for housekeeping: then the dialog asks for a reason (audited override).
 * Otherwise the check-in is done and the guest QR dialog follows.
 */
async function confirmOverrideIfAsked(page: Page): Promise<void> {
  const reason = page.getByRole('dialog').getByLabel('Reason');
  const outcome = await Promise.race([
    reason.waitFor({ state: 'visible' }).then(() => 'override' as const),
    page
      .getByTestId('guest-qr')
      .waitFor({ state: 'visible' })
      .then(() => 'done' as const),
  ]);
  if (outcome === 'override') {
    await reason.fill('Guest agreed to wait for the final touch-up');
    await page.getByRole('dialog').getByRole('button', { name: 'Check in anyway' }).click();
  }
}
