import { Page, WebSocketRoute } from '@playwright/test';
import { randomUUID } from 'node:crypto';
import { expect, test } from './support/fixtures';
import { apiSession, addDays, BAR_RATE_PLAN, BoardRoom, businessDate, users } from './support/staff';

/**
 * Live Room Board and Ops Timeline (tasks 2.5, 2.6) against the real stack. A second session — the receptionist
 * through the API, as another workstation would — changes a room; the board in the browser must show it.
 * Test data (walk-ins) is created here through the public API, in a room of the test's own (ownRooms).
 */
const receptionist = users.receptionist;

async function walkIn(baseURL: string, room: BoardRoom): Promise<string> {
  const api = await apiSession(baseURL);
  const today = await businessDate(api);
  const response = await api.post('/api/stays/walk-in', {
    headers: { 'Idempotency-Key': randomUUID() },
    data: {
      roomId: room.roomId,
      departure: addDays(today, 1),
      ratePlanId: BAR_RATE_PLAN,
      adults: 1,
      children: 0,
      booker: { firstName: 'Test', lastName: 'Walk-in', language: 'en', email: null, phone: null, vipLevel: 0 },
      overrideReason: null,
    },
  });
  expect(response.status(), await response.text()).toBe(201);
  const stayId = ((await response.json()) as { id: string }).id;
  await api.dispose();
  return stayId;
}

async function signIn(page: Page, path: string): Promise<void> {
  await page.goto('/login');
  await page.getByLabel('Email').fill(receptionist.email);
  await page.getByLabel('Password').fill(receptionist.password);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page).toHaveURL(/\/command-center$/);
  await page.goto(path);
  await expect(page.getByRole('status').filter({ hasText: 'Live' })).toBeVisible();
}

const cell = (page: Page, number: string) => page.locator(`hos-room-cell button[data-room="${number}"]`);

test('a check-out in another session shows on the board in under a second', async ({ page, baseURL, ownRooms }) => {
  const room = (await ownRooms(1)).room(0);
  const stayId = await walkIn(baseURL ?? '', room);
  const api = await apiSession(baseURL ?? '');

  await signIn(page, '/room-board');
  await expect(cell(page, room.number)).toHaveAttribute('data-occupancy', 'Occupied', { timeout: 30_000 });

  // The change happens when the check-out commits (its response). From then on the outbox (woken by NOTIFY), the
  // Insights projection and the SignalR hint must reach the screen in under a second. The total from sending the
  // request (including the multi-module check-out transaction itself) is reported too.
  const sent = Date.now();
  let committed = 0;
  const checkOut = api
    .post(`/api/stays/${stayId}/check-out`, { headers: { 'Idempotency-Key': randomUUID() } })
    .then((response) => {
      committed = Date.now();
      return response;
    });
  await expect(cell(page, room.number)).toHaveAttribute('data-occupancy', 'Vacant', { timeout: 5_000 });
  const visible = Date.now();
  expect((await checkOut).ok()).toBeTruthy();
  await expect(cell(page, room.number)).toHaveAttribute('data-cleanliness', 'Dirty');

  const afterCommit = Math.max(0, visible - committed);
  const total = visible - sent;
  test
    .info()
    .annotations.push({ type: 'board latency', description: `${afterCommit} ms after commit, ${total} ms total` });
  console.log(`Live Room Board: check-out visible ${afterCommit} ms after the commit (${total} ms from the request)`);
  expect(afterCommit).toBeLessThan(1_000);

  // The Ops Timeline tells the same story in words.
  await page.getByRole('link', { name: 'Ops Timeline' }).click();
  await expect(page.getByText(`Room ${room.number} checked out`).first()).toBeVisible();
  await api.dispose();
});

test('after the connection drops and returns, the board catches up with what it missed', async ({
  page,
  baseURL,
  ownRooms,
}) => {
  const room = (await ownRooms(1)).room(0);
  const api = await apiSession(baseURL ?? '');

  // Proxy the hub's WebSocket so the test can cut it; while "offline", negotiation fails too (no fallback transport).
  let offline = false;
  const sockets: WebSocketRoute[] = [];
  await page.routeWebSocket(/\/hubs\/ops/, (socket) => {
    if (offline) {
      void socket.close();
      return;
    }
    socket.connectToServer();
    sockets.push(socket);
  });
  await page.route(/\/hubs\/ops\/negotiate/, (route) =>
    offline ? route.abort('internetdisconnected') : route.fallback(),
  );

  await signIn(page, '/room-board');
  await expect(cell(page, room.number)).toHaveAttribute('data-occupancy', 'Vacant');

  offline = true;
  await Promise.all(sockets.splice(0).map((socket) => socket.close()));
  await expect(page.getByRole('status').filter({ hasText: /Reconnecting|Offline/ })).toBeVisible();

  // Changed while the browser is disconnected: the realtime hint cannot reach it.
  const stayId = await walkIn(baseURL ?? '', room);
  // Deliberate wait: proves the absence of an update while offline (nothing to wait for instead).
  // eslint-disable-next-line playwright/no-wait-for-timeout
  await page.waitForTimeout(1_500);
  await expect(cell(page, room.number)).toHaveAttribute('data-occupancy', 'Vacant');

  // Back online: SignalR reconnects, the store reloads the board (resync) and the cell shows the missed change.
  offline = false;
  await expect(page.getByRole('status').filter({ hasText: 'Live' })).toBeVisible({ timeout: 40_000 });
  await expect(cell(page, room.number)).toHaveAttribute('data-occupancy', 'Occupied');

  // The guest leaves again, so the stay list does not grow with every run.
  await api.post(`/api/stays/${stayId}/check-out`, { headers: { 'Idempotency-Key': randomUUID() } });
  await api.dispose();
});
