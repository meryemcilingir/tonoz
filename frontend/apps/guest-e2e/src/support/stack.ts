import { APIRequestContext, expect, request as playwrightRequest } from '@playwright/test';

/** The staff origin of the compose stack: guest access is created there by reception, as in the hotel. */
export const STAFF_URL = process.env['STAFF_BASE_URL'] || 'http://localhost:4200';

const PASSWORD = 'Aurora-Demo-2026!';
export const receptionist = { email: 'reception@aurora.test', password: PASSWORD };
export const owner = { email: 'owner@aurora.test', password: PASSWORD };

export async function staffApi(user = receptionist): Promise<APIRequestContext> {
  const anonymous = await playwrightRequest.newContext({ baseURL: STAFF_URL });
  const login = await anonymous.post('/api/sessions', { data: user });
  expect(login.ok(), await login.text()).toBeTruthy();
  const body = (await login.json()) as { accessToken: string; tenants: { properties: { id: string }[]; id: string }[] };
  await anonymous.dispose();
  let token = body.accessToken;
  const tenant = body.tenants.at(0);
  if (user === owner && tenant) {
    // The owner works at organisation level: pick the boutique hotel (the receptionist's property).
    const select = await playwrightRequest.newContext({
      baseURL: STAFF_URL,
      extraHTTPHeaders: { Authorization: `Bearer ${token}` },
    });
    const selected = await select.post('/api/sessions/current/select-property', {
      data: { tenantId: tenant.id, propertyId: '0193c000-0000-7000-8000-000000000011' },
    });
    expect(selected.ok(), await selected.text()).toBeTruthy();
    token = ((await selected.json()) as { accessToken: string }).accessToken;
    await select.dispose();
  }
  return playwrightRequest.newContext({ baseURL: STAFF_URL, extraHTTPHeaders: { Authorization: `Bearer ${token}` } });
}

export interface InHouseGuest {
  readonly stayId: string;
  readonly roomId: string;
  readonly roomNumber: string;
  readonly lastName: string;
}

/**
 * The `index`-th in-house guest of the boutique hotel (dev seed, ordered by room), with the booker's last name for the
 * room QR check. Tests use different guests, so one test's revocation never touches another's.
 */
export async function inHouseGuest(api: APIRequestContext, index: number): Promise<InHouseGuest> {
  const stays = (await (await api.get('/api/stays')).json()) as {
    id: string;
    roomId: string;
    roomNumber: string;
    reservationId: string;
  }[];
  const stay = stays.at(index);
  if (!stay) {
    throw new Error(`The demo hotel has ${stays.length} guests in house; the test needs at least ${index + 1}.`);
  }
  const reservation = (await (await api.get(`/api/reservations/${stay.reservationId}`)).json()) as {
    booker: { lastName: string };
  };
  return { stayId: stay.id, roomId: stay.roomId, roomNumber: stay.roomNumber, lastName: reservation.booker.lastName };
}

/** A new check-in QR link for the stay (reception, G2 path a). */
export async function checkInLink(api: APIRequestContext, stayId: string): Promise<string> {
  const response = await api.post(`/api/stays/${stayId}/guest-access`);
  expect(response.ok(), await response.text()).toBeTruthy();
  return ((await response.json()) as { url: string }).url;
}

/** A new static room QR link (property setup, G2 path b). */
export async function roomLink(ownerApi: APIRequestContext, roomId: string): Promise<string> {
  const response = await ownerApi.post(`/api/rooms/${roomId}/qr-code`);
  expect(response.ok(), await response.text()).toBeTruthy();
  return ((await response.json()) as { url: string }).url;
}

/** The link's path and fragment on the guest origin under test (the API prints its configured base URL). */
export function onGuestOrigin(link: string): string {
  const url = new URL(link);
  return url.pathname + url.hash;
}
