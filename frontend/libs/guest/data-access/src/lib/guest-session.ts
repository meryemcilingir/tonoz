import { HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import {
  Api,
  getGuestRoomEntry,
  GuestRoomEntryResponse,
  GuestSessionResponse,
  startGuestSession,
  verifyRoomGuest,
} from '@hos/shared/api-client';

/** localStorage key of the device token (ADR-0022: acceptable only under the guest app's strict CSP). */
export const DEVICE_TOKEN_KEY = 'hos.guest.device';

/** Where the guest's access stands: not checked yet, active, never had one on this device, or ended (check-out). */
export type GuestAccessState = 'unknown' | 'active' | 'none' | 'ended';

/** The outcome of the last-name check on a room's static QR (G2 path b). */
export type RoomVerification =
  | { readonly kind: 'verified' }
  | { readonly kind: 'mismatch' }
  | { readonly kind: 'no-stay' }
  | { readonly kind: 'unknown-room' }
  | { readonly kind: 'throttled'; readonly retryAfterSeconds: number }
  | { readonly kind: 'failed' };

/**
 * The guest's session (ADR-0022). The **device token** — the check-in QR's token or the one a room verification
 * issued — is kept in `localStorage`; the short **guest JWT** lives in memory only and is exchanged again from the
 * device token when it expires or the API answers 401. When the exchange is refused, the access has ended
 * (check-out, revoked by reception) and the device token is forgotten.
 */
@Injectable({ providedIn: 'root' })
export class GuestSession {
  private readonly api = inject(Api);
  private jwt: { token: string; expiresAt: number } | null = null;
  private exchanging: Promise<boolean> | null = null;
  private readonly stateSignal = signal<GuestAccessState>('unknown');

  readonly state = this.stateSignal.asReadonly();

  /** The JWT for a guest API call, or null (the interceptor then exchanges first). */
  bearer(): string | null {
    return this.jwt && this.jwt.expiresAt - Date.now() > 30_000 ? this.jwt.token : null;
  }

  /** G2 path a: the token from the check-in QR becomes this device's token. */
  async enterWithToken(token: string): Promise<boolean> {
    const ok = await this.exchange(token);
    if (ok) {
      this.storeDevice(token);
    }
    return ok;
  }

  /** G2 path b, first step: does the scanned room have a guest in house? `null`: the code is not known. */
  async roomEntry(roomCode: string): Promise<GuestRoomEntryResponse['status'] | null> {
    try {
      return (await this.api.invoke(getGuestRoomEntry, { body: { roomCode } })).status;
    } catch (error) {
      if (status(error) === 404) {
        return null;
      }
      throw error;
    }
  }

  /** G2 path b: the room code and the booker's last name → a device token for this phone and a session. */
  async verifyRoom(roomCode: string, lastName: string): Promise<RoomVerification> {
    try {
      const session = await this.api.invoke(verifyRoomGuest, { body: { roomCode, lastName } });
      if (session.deviceToken) {
        this.storeDevice(session.deviceToken);
      }
      this.accept(session);
      return { kind: 'verified' };
    } catch (error) {
      switch (code(error)) {
        case 'guest.verification_failed':
          return { kind: 'mismatch' };
        case 'guest.no_stay_in_room':
          return { kind: 'no-stay' };
        case 'guest.room_unknown':
          return { kind: 'unknown-room' };
        case 'guest.verification_throttled':
        case 'rate_limit.exceeded':
          return { kind: 'throttled', retryAfterSeconds: retryAfter(error) };
        default:
          return { kind: 'failed' };
      }
    }
  }

  /** A usable JWT, exchanging the stored device token when needed. Concurrent callers share one exchange. */
  async ensure(): Promise<boolean> {
    if (this.bearer()) {
      return true;
    }

    const device = this.readDevice();
    if (!device) {
      this.stateSignal.set(this.stateSignal() === 'ended' ? 'ended' : 'none');
      return false;
    }

    this.exchanging ??= this.exchange(device).finally(() => (this.exchanging = null));
    return this.exchanging;
  }

  /** After a 401 on a guest call: drop the JWT and exchange the device token once more. */
  renew(): Promise<boolean> {
    this.jwt = null;
    return this.ensure();
  }

  private async exchange(token: string): Promise<boolean> {
    try {
      this.accept(await this.api.invoke(startGuestSession, { body: { token } }));
      return true;
    } catch (error) {
      if (status(error) === 401) {
        this.end();
        return false;
      }
      throw error;
    }
  }

  private accept(session: GuestSessionResponse): void {
    this.jwt = { token: session.accessToken, expiresAt: Date.parse(session.accessTokenExpiresAt) };
    this.stateSignal.set('active');
  }

  /** The access is over (check-out or revoked): forget everything on this device. */
  private end(): void {
    this.jwt = null;
    try {
      localStorage.removeItem(DEVICE_TOKEN_KEY);
    } catch {
      // Storage unavailable: nothing was kept.
    }
    this.stateSignal.set('ended');
  }

  private storeDevice(token: string): void {
    try {
      localStorage.setItem(DEVICE_TOKEN_KEY, token);
    } catch {
      // Private mode: the session lasts as long as this page.
    }
  }

  private readDevice(): string | null {
    try {
      return localStorage.getItem(DEVICE_TOKEN_KEY);
    } catch {
      return null;
    }
  }
}

function status(error: unknown): number | undefined {
  return error instanceof HttpErrorResponse ? error.status : undefined;
}

function code(error: unknown): string | undefined {
  return error instanceof HttpErrorResponse ? (error.error as { code?: string } | null)?.code : undefined;
}

function retryAfter(error: unknown): number {
  const header = error instanceof HttpErrorResponse ? Number(error.headers.get('Retry-After')) : NaN;
  return Number.isFinite(header) && header > 0 ? header : 900;
}
