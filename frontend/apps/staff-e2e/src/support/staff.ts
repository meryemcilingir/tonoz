import { APIRequestContext, expect, Page, request as playwrightRequest } from '@playwright/test';
import { randomUUID } from 'node:crypto';

/** Users of the dev seed (scripts/seed/dev-seed.sql); password for all: local only. */
const PASSWORD = 'Aurora-Demo-2026!';
export const users = {
  receptionist: { email: 'reception@aurora.test', password: PASSWORD },
  frontOffice: { email: 'frontoffice@aurora.test', password: PASSWORD },
  owner: { email: 'owner@aurora.test', password: PASSWORD },
  hkSupervisor: { email: 'hk.supervisor@aurora.test', password: PASSWORD },
  housekeeper: { email: 'housekeeper@aurora.test', password: PASSWORD },
  maintenance: { email: 'maintenance@aurora.test', password: PASSWORD },
} as const;
export type User = (typeof users)[keyof typeof users];

/** Signs in through the login page and waits for the Command Center. */
export async function signIn(page: Page, user: User): Promise<void> {
  await page.goto('/login');
  await page.getByLabel('Email').fill(user.email);
  await page.getByLabel('Password').fill(user.password);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page).toHaveURL(/\/command-center$/);
}

/** Another workstation: an API session of its own (own refresh cookie, own access token). */
export async function apiSession(baseURL: string, user: User = users.receptionist): Promise<APIRequestContext> {
  const anonymous = await playwrightRequest.newContext({ baseURL });
  const login = await anonymous.post('/api/sessions', { data: user });
  expect(login.ok()).toBeTruthy();
  const { accessToken } = (await login.json()) as { accessToken: string };
  await anonymous.dispose();
  return playwrightRequest.newContext({ baseURL, extraHTTPHeaders: { Authorization: `Bearer ${accessToken}` } });
}

export async function businessDate(api: APIRequestContext): Promise<string> {
  const response = await api.get('/api/business-day');
  expect(response.ok()).toBeTruthy();
  return ((await response.json()) as { date: string }).date;
}

export function addDays(isoDate: string, days: number): string {
  const date = new Date(`${isoDate}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}

export function idempotencyHeaders(): Record<string, string> {
  return { 'Idempotency-Key': randomUUID() };
}

/** A unique last name, so a test finds exactly its own guest in shared demo data. */
export function uniqueName(prefix: string): string {
  return `${prefix}${randomUUID().slice(0, 6).toUpperCase()}`;
}

/** BAR of the template hotel (scripts/seed/dev-seed.sql). */
export const BAR_RATE_PLAN = '0193c000-0000-7000-8000-000000000701';

export interface BoardRoom {
  roomId: string;
  number: string;
  roomTypeId: string;
  occupancy: string;
  cleanliness: string | null;
  operational: string;
  arrivalToday: boolean;
  flags: string[];
}

export async function boardRooms(api: APIRequestContext): Promise<BoardRoom[]> {
  const response = await api.get('/api/insights/room-board');
  expect(response.ok()).toBeTruthy();
  return ((await response.json()) as { rooms: BoardRoom[] }).rooms;
}

/** Books one room of the room's type for `[arrival, arrival + nights)` through the API (BAR, 1 adult). */
export async function book(
  api: APIRequestContext,
  room: BoardRoom,
  arrival: string,
  nights: number,
  lastName: string,
  expectedArrivalTime: string | null = null,
): Promise<{ reservationId: string; lineId: string }> {
  const response = await api.post('/api/reservations', {
    headers: idempotencyHeaders(),
    data: {
      arrival,
      departure: addDays(arrival, nights),
      source: 'Phone',
      expectedArrivalTime,
      booker: { firstName: 'E2E', lastName, language: 'en', vipLevel: 0 },
      lines: [{ roomTypeId: room.roomTypeId, ratePlanId: BAR_RATE_PLAN, adults: 1, children: 0 }],
    },
  });
  expect(response.status(), await response.text()).toBe(201);
  const body = (await response.json()) as { id: string; lines: { id: string }[] };
  return { reservationId: body.id, lineId: body.lines[0]?.id ?? '' };
}

/**
 * Assigns the room — one request: an early check-out ends the room's segment and releases its nights in its own
 * transaction (ADR-0020), so there is nothing to wait for.
 */
export async function assignRoom(
  api: APIRequestContext,
  booking: { reservationId: string; lineId: string },
  roomId: string,
): Promise<void> {
  const response = await api.put(`/api/reservations/${booking.reservationId}/lines/${booking.lineId}/room`, {
    data: { roomId, allowTypeChange: false },
  });
  expect(response.status(), await response.text()).toBe(200);
}

/** The template hotel of the dev seed (scripts/seed/dev-seed.sql), where the API sessions above work. */
export const DEMO_PROPERTY = '0193c000-0000-7000-8000-000000000011';

/**
 * An API session of the owner on the template hotel: the only seeded role with property.setup.manage (and rates.manage),
 * used to give a test rooms of its own.
 */
export async function setupSession(baseURL: string): Promise<APIRequestContext> {
  const anonymous = await playwrightRequest.newContext({ baseURL });
  const login = await anonymous.post('/api/sessions', { data: users.owner });
  expect(login.ok()).toBeTruthy();
  const signedIn = (await login.json()) as {
    accessToken: string;
    tenants: { id: string; properties: { id: string }[] }[];
  };
  const tenant = signedIn.tenants.find((candidate) =>
    candidate.properties.some((property) => property.id === DEMO_PROPERTY),
  );
  const selected = await anonymous.post('/api/sessions/current/select-property', {
    headers: { Authorization: `Bearer ${signedIn.accessToken}` },
    data: { tenantId: tenant?.id, propertyId: DEMO_PROPERTY },
  });
  expect(selected.status(), await selected.text()).toBe(200);
  const { accessToken } = (await selected.json()) as { accessToken: string };
  await anonymous.dispose();
  return playwrightRequest.newContext({ baseURL, extraHTTPHeaders: { Authorization: `Bearer ${accessToken}` } });
}

/** Rooms that belong to one test: a room type of its own (BAR priced) with `count` new rooms, vacant and clean. */
export interface OwnRooms {
  roomTypeId: string;
  /** The room type's code, as the availability search and the board show it. */
  code: string;
  rooms: BoardRoom[];
  /** The room at `index` (0-based) of `rooms`. */
  room(index: number): BoardRoom;
}

/** Nights ahead of the business date that the own room type has a BAR price for. */
const OWN_ROOMS_PRICED_DAYS = 60;

/**
 * Gives the calling test rooms nobody else books or uses (the template hotel is shared by the whole suite and busy, so
 * "a free room" would depend on what ran before): a new room type with its own BAR prices and `count` new rooms on the
 * first floor. New rooms start Clean (owner, 2026-12-13). Returns once the board and the availability search know them.
 * `releaseOwnRooms` frees and deactivates the rooms again (rooms are never deleted), so the board keeps its size.
 */
export async function createOwnRooms(baseURL: string, count: number): Promise<OwnRooms> {
  const setup = await setupSession(baseURL);
  try {
    const tag = randomUUID().replace(/-/g, '').slice(0, 6).toUpperCase();
    const code = `E${tag}`;
    const type = await setup.post('/api/room-types', {
      data: { code, name: `E2E ${tag}`, baseOccupancy: 1, maxOccupancy: 2, description: null, amenities: [] },
    });
    expect(type.status(), await type.text()).toBe(201);
    const roomTypeId = ((await type.json()) as { id: string }).id;

    const today = await businessDate(setup);
    const prices = await setup.put(`/api/rate-plans/${BAR_RATE_PLAN}/daily-rates`, {
      data: {
        roomTypeIds: [roomTypeId],
        from: today,
        to: addDays(today, OWN_ROOMS_PRICED_DAYS),
        daysOfWeek: null,
        amount: { amount: '120.00', currency: 'EUR' },
      },
    });
    expect(prices.status(), await prices.text()).toBe(200);

    const floors = (await (await setup.get('/api/floors')).json()) as { id: string; number: number }[];
    const floor = [...floors].sort((a, b) => a.number - b.number)[0];
    const ids: string[] = [];
    for (let index = 1; index <= count; index++) {
      const room = await setup.post('/api/rooms', {
        data: { number: `${tag}-${index}`, floorId: floor?.id, roomTypeId, features: [] },
      });
      expect(room.status(), await room.text()).toBe(201);
      ids.push(((await room.json()) as { id: string }).id);
    }

    // The board (Insights), cleanliness (Housekeeping) and inventory (Reservations) follow through the outbox.
    let rooms: BoardRoom[] = [];
    await expect
      .poll(
        async () => {
          rooms = (await boardRooms(setup)).filter((room) => ids.includes(room.roomId));
          // A dimension event can open a board row before the room's own event names it (insights.md): wait for the number too.
          return rooms.filter((room) => room.cleanliness === 'Clean' && room.occupancy === 'Vacant' && !!room.number)
            .length;
        },
        { timeout: 30_000, message: 'the own rooms appear clean and vacant on the board' },
      )
      .toBe(count);
    await expect
      .poll(
        async () => {
          const search = await setup.get(`/api/availability?arrival=${today}&departure=${addDays(today, 1)}&adults=1`);
          const types = ((await search.json()) as { roomTypes: { code: string; available: number }[] }).roomTypes;
          return types.find((candidate) => candidate.code === code)?.available ?? 0;
        },
        { timeout: 30_000, message: 'the own room type is bookable' },
      )
      .toBe(count);
    const room = (index: number): BoardRoom => {
      const found = rooms[index];
      if (!found) {
        throw new Error(`Only ${rooms.length} own rooms.`);
      }
      return found;
    };
    return { roomTypeId, code, rooms, room };
  } finally {
    await setup.dispose();
  }
}

/** Days from the business date in which the suite books its own rooms (every test books today or tomorrow). */
const OWN_ROOMS_BOOKED_DAYS = 14;

/**
 * Frees and deactivates a test's own rooms (their type stays: a room type with rooms is never deleted). A room with a
 * guest in it or booked into it cannot be deactivated (ADR-0021, M6), and a test that failed half-way may leave either
 * behind: guests still in the rooms are checked out (any balance paid first) and bookings still holding them are
 * unassigned. Then every deactivation must succeed, so the template hotel's board keeps its size.
 */
export async function releaseOwnRooms(baseURL: string, own: OwnRooms): Promise<void> {
  const setup = await setupSession(baseURL);
  // The owner manages rooms but does not work the desk: check-outs and room assignments are the receptionist's.
  const desk = await apiSession(baseURL, users.receptionist);
  try {
    const ids = new Set(own.rooms.map((room) => room.roomId));
    const stays = (await (await desk.get('/api/stays')).json()) as { id: string; roomId: string }[];
    for (const stay of stays.filter((candidate) => ids.has(candidate.roomId))) {
      await checkOutSettled(desk, stay.id);
    }

    const today = await businessDate(desk);
    for (let from = -1; from < OWN_ROOMS_BOOKED_DAYS; from += 7) {
      const list = await desk.get(
        `/api/reservations?arrivalFrom=${addDays(today, from)}&arrivalTo=${addDays(today, from + 6)}&status=Confirmed`,
      );
      expect(list.status(), await list.text()).toBe(200);
      const reservations = (await list.json()) as {
        id: string;
        lines: { id: string; rooms: { roomId: string }[] }[];
      }[];
      for (const reservation of reservations) {
        for (const line of reservation.lines.filter((candidate) =>
          candidate.rooms.some((room) => ids.has(room.roomId)),
        )) {
          const unassigned = await desk.delete(`/api/reservations/${reservation.id}/lines/${line.id}/room`);
          expect(unassigned.ok(), await unassigned.text()).toBeTruthy();
        }
      }
    }

    for (const room of own.rooms) {
      const deactivated = await setup.delete(`/api/rooms/${room.roomId}`);
      expect(deactivated.status(), await deactivated.text()).toBe(204);
    }
  } finally {
    await desk.dispose();
    await setup.dispose();
  }
}

/** Checks an in-house stay out, paying its balance first when there is one (F6: check-out needs balance 0). */
async function checkOutSettled(api: APIRequestContext, stayId: string): Promise<void> {
  const folios = await api.get(`/api/folios?stayId=${stayId}`);
  if (folios.ok()) {
    const folio = (await folios.json()) as { id: string; balance: { amount: string | number; currency: string } };
    if (Number(folio.balance.amount) !== 0) {
      const paid = await api.post(`/api/folios/${folio.id}/payments`, {
        headers: idempotencyHeaders(),
        data: { amount: folio.balance, method: 'Cash' },
      });
      expect(paid.ok(), await paid.text()).toBeTruthy();
    }
  }
  const checkedOut = await api.post(`/api/stays/${stayId}/check-out`, { headers: idempotencyHeaders() });
  expect(checkedOut.ok(), await checkedOut.text()).toBeTruthy();
}

/** A walk-in guest checked in to the room until tomorrow (BAR, 1 adult); returns the stay. */
export async function walkIn(api: APIRequestContext, roomId: string, lastName: string): Promise<string> {
  const today = await businessDate(api);
  const response = await api.post('/api/stays/walk-in', {
    headers: idempotencyHeaders(),
    data: {
      roomId,
      departure: addDays(today, 1),
      ratePlanId: BAR_RATE_PLAN,
      adults: 1,
      children: 0,
      booker: { firstName: 'E2E', lastName, language: 'en', email: null, phone: null, vipLevel: 0 },
      overrideReason: null,
    },
  });
  expect(response.status(), await response.text()).toBe(201);
  return ((await response.json()) as { id: string }).id;
}

/**
 * The guest's check-in QR link for the stay (reception mints it, rule F2), on the guest app's own origin
 * (http://localhost:4300 on the compose stack; the API prints its configured guest app URL).
 */
export async function guestLink(api: APIRequestContext, stayId: string): Promise<string> {
  const response = await api.post(`/api/stays/${stayId}/guest-access`);
  expect(response.ok(), await response.text()).toBeTruthy();
  return ((await response.json()) as { url: string }).url;
}
