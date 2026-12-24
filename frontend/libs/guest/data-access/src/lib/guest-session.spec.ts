import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { guestAuthInterceptor } from './guest-auth.interceptor';
import { DEVICE_TOKEN_KEY, GuestSession } from './guest-session';

const session = (token: string) => ({
  accessToken: token,
  accessTokenExpiresAt: new Date(Date.now() + 15 * 60_000).toISOString(),
  deviceToken: null,
});

function setUp() {
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(withInterceptors([guestAuthInterceptor])),
      provideHttpClientTesting(),
      provideRouter([]),
    ],
  });
  return {
    guest: TestBed.inject(GuestSession),
    http: TestBed.inject(HttpTestingController),
    client: TestBed.inject(HttpClient),
  };
}

const settle = () => new Promise((resolve) => setTimeout(resolve));

describe('guest session', () => {
  beforeEach(() => localStorage.clear());

  it('keeps the check-in token as the device token and the JWT in memory only', async () => {
    const { guest, http } = setUp();

    const entering = guest.enterWithToken('qr-token');
    const exchange = http.expectOne('/api/guest/sessions');
    expect(exchange.request.body).toEqual({ token: 'qr-token' });
    expect(exchange.request.headers.has('Authorization')).toBe(false);
    exchange.flush(session('jwt-1'));

    expect(await entering).toBe(true);
    expect(localStorage.getItem(DEVICE_TOKEN_KEY)).toBe('qr-token');
    expect(JSON.stringify(localStorage)).not.toContain('jwt-1');
    expect(guest.state()).toBe('active');
  });

  it('a refused exchange ends the access and forgets the device token', async () => {
    localStorage.setItem(DEVICE_TOKEN_KEY, 'old-token');
    const { guest, http } = setUp();

    const ensuring = guest.ensure();
    http
      .expectOne('/api/guest/sessions')
      .flush({ code: 'guest.access_invalid' }, { status: 401, statusText: 'Unauthorized' });

    expect(await ensuring).toBe(false);
    expect(localStorage.getItem(DEVICE_TOKEN_KEY)).toBeNull();
    expect(guest.state()).toBe('ended');
  });

  it('guest calls carry the JWT; on a 401 the device token is exchanged once more and the call retried', async () => {
    localStorage.setItem(DEVICE_TOKEN_KEY, 'device');
    const { client, http } = setUp();

    const call = firstValueFrom(client.get('/api/guest/stay'));
    await settle();
    http.expectOne('/api/guest/sessions').flush(session('jwt-1'));
    await settle();
    const first = http.expectOne('/api/guest/stay');
    expect(first.request.headers.get('Authorization')).toBe('Bearer jwt-1');
    first.flush({ code: 'guest.access_ended' }, { status: 401, statusText: 'Unauthorized' });
    await settle();
    http.expectOne('/api/guest/sessions').flush(session('jwt-2'));
    await settle();
    const retry = http.expectOne('/api/guest/stay');
    expect(retry.request.headers.get('Authorization')).toBe('Bearer jwt-2');
    retry.flush({ roomNumber: '204' });

    expect(await call).toEqual({ roomNumber: '204' });
  });

  it('when the access has ended the app shows so', async () => {
    localStorage.setItem(DEVICE_TOKEN_KEY, 'device');
    const { client, http } = setUp();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);

    const call = firstValueFrom(client.get('/api/guest/stay')).catch((error: unknown) => error);
    await settle();
    http.expectOne('/api/guest/sessions').flush(session('jwt-1'));
    await settle();
    http.expectOne('/api/guest/stay').flush({}, { status: 401, statusText: 'Unauthorized' });
    await settle();
    http.expectOne('/api/guest/sessions').flush({}, { status: 401, statusText: 'Unauthorized' });

    await call;
    expect(navigate).toHaveBeenCalledWith('/ended');
    expect(localStorage.getItem(DEVICE_TOKEN_KEY)).toBeNull();
  });

  it('maps the room verification answers to what the guest is told', async () => {
    const { guest, http } = setUp();
    const answers: [Record<string, string>, number, Record<string, string>, string][] = [
      [{ code: 'guest.verification_failed' }, 401, {}, 'mismatch'],
      [{ code: 'guest.no_stay_in_room' }, 422, {}, 'no-stay'],
      [{ code: 'guest.room_unknown' }, 404, {}, 'unknown-room'],
      [{ code: 'guest.verification_throttled' }, 429, { 'Retry-After': '300' }, 'throttled'],
    ];
    for (const [body, status, headers, kind] of answers) {
      const verifying = guest.verifyRoom('code', 'Hopper');
      http.expectOne('/api/guest/room-entry/verifications').flush(body, { status, statusText: 'x', headers });
      const result = await verifying;
      expect(result.kind).toBe(kind);
      if (result.kind === 'throttled') {
        expect(result.retryAfterSeconds).toBe(300);
      }
    }

    const verified = guest.verifyRoom('code', 'Hopper');
    http.expectOne('/api/guest/room-entry/verifications').flush({ ...session('jwt'), deviceToken: 'device-2' });
    expect((await verified).kind).toBe('verified');
    expect(localStorage.getItem(DEVICE_TOKEN_KEY)).toBe('device-2');
  });
});
