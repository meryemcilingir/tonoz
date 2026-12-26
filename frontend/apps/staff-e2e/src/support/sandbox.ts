import { APIRequestContext, expect, Page, request as playwrightRequest } from '@playwright/test';

/** A demo sandbox: a fresh copy of the template hotel (and its sibling) on today's date, only for one test. */
export interface Sandbox {
  id: string;
  token: string;
  /** The tenant of the copied template hotel. */
  tenantId: string;
}

/** A role's session in the sandbox (the demo role switch: a real session and token, ADR-0007). */
export interface SandboxSession {
  /** The whole session response, as the API's sign-in would return it. */
  session: { accessToken: string; propertyId: string | null; user: { displayName: string } };
  /** API calls as that role. */
  api: APIRequestContext;
}

/** Creates a sandbox (`POST /api/demo/sandboxes`, Development has the demo on). */
export async function createSandbox(baseURL: string): Promise<Sandbox> {
  const anonymous = await playwrightRequest.newContext({ baseURL });
  const response = await anonymous.post('/api/demo/sandboxes', { data: {} });
  expect(response.status(), await response.text()).toBe(201);
  const body = (await response.json()) as { id: string; token: string; hotel: { tenantId: string } };
  await anonymous.dispose();
  return { id: body.id, token: body.token, tenantId: body.hotel.tenantId };
}

/** Signs in as a demo role of the sandbox's hotel (the role switch's names; Manager is the general manager). */
export async function sandboxSession(
  baseURL: string,
  sandbox: Sandbox,
  role: 'Receptionist' | 'FrontOfficeManager' | 'Housekeeper' | 'Technician' | 'MaintenanceSupervisor' | 'Manager',
): Promise<SandboxSession> {
  const anonymous = await playwrightRequest.newContext({ baseURL });
  const response = await anonymous.post(`/api/demo/sandboxes/${sandbox.id}/switch-role`, {
    headers: { 'X-Demo-Token': sandbox.token },
    data: { role, hotel: 'Hotel' },
  });
  expect(response.status(), await response.text()).toBe(200);
  const session = (await response.json()) as SandboxSession['session'];
  await anonymous.dispose();
  const api = await playwrightRequest.newContext({
    baseURL,
    extraHTTPHeaders: { Authorization: `Bearer ${session.accessToken}` },
  });
  return { session, api };
}

/**
 * Opens the staff app in `page` signed in as the sandbox session. The app restores a session on start with
 * `POST /api/sessions/current/refresh`; a demo role has no refresh cookie (its panel renews through the role switch),
 * so that call is answered with the role's session here.
 */
export async function signInToSandbox(page: Page, sandbox: SandboxSession): Promise<void> {
  await page.route('**/api/sessions/current/refresh', (route) => route.fulfill({ json: sandbox.session }));
  await page.goto('/command-center');
  await expect(page.getByRole('heading', { name: 'Command Center', level: 1 })).toBeVisible();
}

/** Removes the sandbox and both its hotels (the demo's "Reset"). */
export async function deleteSandbox(baseURL: string, sandbox: Sandbox): Promise<void> {
  const anonymous = await playwrightRequest.newContext({ baseURL });
  await anonymous.delete(`/api/demo/sandboxes/${sandbox.id}`, { headers: { 'X-Demo-Token': sandbox.token } });
  await anonymous.dispose();
}
