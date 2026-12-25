import { APIRequestContext } from '@playwright/test';
import { expect, test } from './support/fixtures';
import { apiSession, guestLink, signIn, uniqueName, users, walkIn } from './support/staff';

/** Room-service staff of the dev seed (task 3.4). */
const kitchen = { email: 'kitchen@aurora.test', password: 'Aurora-Demo-2026!' } as const;
const fbManager = { email: 'fb.manager@aurora.test', password: 'Aurora-Demo-2026!' } as const;

/**
 * Task 3.5: the guest's bill is live. The guest keeps "My bill" open on the phone; the moment the runner delivers the
 * order the charge is there (D3), and when the F&B manager cancels the delivered order on the F&B report the correction
 * appears next to it and the balance goes back — all without a reload. The guest sits in the test's own room.
 */
test('guest bill: a delivered order is charged live and its cancellation on the F&B report corrects it live', async ({
  browser,
  page,
  baseURL,
  ownRooms,
}) => {
  test.setTimeout(150_000);
  const room = (await ownRooms(1)).room(0);
  const desk = await apiSession(baseURL ?? '', users.receptionist);
  const staff = await apiSession(baseURL ?? '', kitchen);
  const stayId = await walkIn(desk, room.roomId, uniqueName('Biller'));

  // The guest orders the (unstocked) soup and keeps the bill open.
  const phone = await browser.newContext({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true });
  const guest = await phone.newPage();
  await guest.goto(await guestLink(desk, stayId));
  await expect(guest.getByTestId('guest-room')).toBeVisible();
  await guest.getByTestId('guest-room-service-link').click();
  const soup = guest.locator('[data-menu-item]').filter({ hasText: 'Red lentil soup' });
  await soup.getByTestId('add-item').click();
  await guest.getByTestId('place-order').click();
  const anyway = guest.getByTestId('order-anyway');
  if (await anyway.isVisible().catch(() => false)) {
    await anyway.click();
  }
  await expect(guest.locator('[data-order]').first()).toBeVisible();
  // In-app navigation: the guest session lives in the page (no reload).
  await guest.locator('a[href="/"]').first().click();
  await guest.getByTestId('guest-bill-link').click();
  await expect(guest.getByRole('heading', { name: 'My bill', level: 1 })).toBeVisible();
  await expect(guest.getByText('Nothing on your bill yet.')).toBeVisible();
  await guest.evaluate(() => ((window as unknown as { __notReloaded: boolean }).__notReloaded = true));

  // Kitchen and runner (through the API): accepted, prepared, ready, picked up, delivered.
  const order = await deliverOpenOrder(staff, stayId);
  const lines = guest.getByTestId('guest-bill-lines').locator('li');
  await expect(lines).toHaveCount(1, { timeout: 15_000 });
  await expect(lines.first()).toContainText('Room service');
  await expect(guest.getByTestId('guest-bill-balance')).not.toHaveText(/0[.,]00/);

  // The F&B manager cancels it on the F&B report (a complaint); the guest's bill shows the correction live.
  await signIn(page, fbManager);
  await page.goto('/dining/report');
  await expect(page.getByRole('heading', { name: 'F&B report', level: 1 })).toBeVisible();
  const delivered = page.getByTestId('fb-delivered').locator(`[data-order-room="${room.number}"]`);
  await delivered.locator('[data-action="cancel-delivered"]').click();
  await page.getByLabel('Reason (shown on the bill)').fill('Soup was cold');
  await page.getByRole('button', { name: 'Cancel order' }).click();
  await expect(page.getByText('Order cancelled.')).toBeVisible();

  await expect(lines).toHaveCount(2, { timeout: 15_000 });
  await expect(lines.nth(1)).toContainText('Room service cancelled: Soup was cold');
  await expect(lines.first()).toContainText('corrected');
  await expect(guest.getByTestId('guest-bill-balance')).toHaveText(/0[.,]00/);
  expect(await guest.evaluate(() => (window as unknown as { __notReloaded?: boolean }).__notReloaded)).toBe(true);
  expect(order).toBeTruthy();

  await phone.close();
  await staff.dispose();
  await desk.dispose();
});

async function deliverOpenOrder(staff: APIRequestContext, stayId: string): Promise<string> {
  const orders = (await (await staff.get(`/api/dining/orders?stayId=${stayId}&open=true`)).json()) as {
    id: string;
    tickets: { id: string }[];
  }[];
  const order = orders[0];
  expect(order, 'the guest order reached the kitchen').toBeTruthy();
  const step = async (path: string) => {
    const response = await staff.post(path, { data: {} });
    expect(response.status(), `${path}: ${await response.text()}`).toBe(200);
  };
  await step(`/api/dining/orders/${order!.id}/acceptance`);
  for (const ticket of order!.tickets) {
    await step(`/api/dining/tickets/${ticket.id}/start`);
    await step(`/api/dining/tickets/${ticket.id}/ready`);
  }
  await step(`/api/dining/orders/${order!.id}/pickup`);
  await step(`/api/dining/orders/${order!.id}/delivery`);
  return order!.id;
}
