import { HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import {
  Api,
  createMyRequest,
  getMyPrivacy,
  GuestRequestResponse,
  listMyRequests,
  RoomPrivacyState,
  setMyPrivacy,
} from '@hos/shared/api-client';
import { idempotent } from '@hos/shared/auth';
import { RealtimeConnection } from '@hos/shared/realtime';

/** What a guest may ask for (the server refuses anything else); `MaintenanceIssue` and `Other` need a description. */
export const GUEST_REQUEST_CATEGORIES = ['Towels', 'Amenities', 'Cleaning', 'MaintenanceIssue', 'Other'] as const;
export type GuestRequestCategory = (typeof GUEST_REQUEST_CATEGORIES)[number];

export function needsDescription(category: GuestRequestCategory): boolean {
  return category === 'MaintenanceIssue' || category === 'Other';
}

/** The outcome of sending a request, in the guest's terms. */
export type SendOutcome =
  | { readonly kind: 'sent' }
  | { readonly kind: 'limited'; readonly retryAfterMinutes: number }
  | { readonly kind: 'failed' };

/** Realtime hints of GuestServices to the guest's stay group (task 3.3). */
export const REQUESTS_CHANGED = 'guest-services.requests-changed';
export const PRIVACY_CHANGED = 'guest-services.privacy-changed';

/**
 * The guest's requests and their room's privacy (DND/MUR), kept live through the guest hub: every hint reloads from the
 * API, the source of truth (realtime.md §1); after a reconnect everything is reloaded.
 */
@Injectable({ providedIn: 'root' })
export class GuestRequestsStore {
  private readonly api = inject(Api);
  private readonly realtime = inject(RealtimeConnection);
  private readonly requestsSignal = signal<GuestRequestResponse[] | null>(null);
  private readonly privacySignal = signal<RoomPrivacyState | null>(null);
  private readonly failedSignal = signal(false);
  private listening = false;

  readonly requests = this.requestsSignal.asReadonly();
  readonly privacy = this.privacySignal.asReadonly();
  readonly failed = this.failedSignal.asReadonly();
  readonly open = computed(() => (this.requestsSignal() ?? []).filter((request) => isOpen(request.status)));
  readonly done = computed(() => (this.requestsSignal() ?? []).filter((request) => !isOpen(request.status)));

  /** Loads both and starts listening (idempotent). */
  async start(): Promise<void> {
    if (!this.listening) {
      this.listening = true;
      this.realtime.onMessage(REQUESTS_CHANGED, () => void this.loadRequests());
      this.realtime.onMessage(PRIVACY_CHANGED, () => void this.loadPrivacy());
      this.realtime.onReconnected(() => void this.reload());
      void this.realtime.start();
    }
    await this.reload();
  }

  async reload(): Promise<void> {
    await Promise.all([this.loadRequests(), this.loadPrivacy()]);
  }

  /** `key` is the user action's Idempotency-Key: a retry of the same tap is answered once. */
  async send(
    category: GuestRequestCategory,
    description: string | null,
    language: string,
    key: string,
  ): Promise<SendOutcome> {
    try {
      await this.api.invoke(
        createMyRequest,
        { body: { category, description: description?.trim() || null, language } },
        idempotent(key),
      );
      await this.loadRequests();
      return { kind: 'sent' };
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 429) {
        const seconds = Number(error.headers.get('Retry-After'));
        return {
          kind: 'limited',
          retryAfterMinutes: Math.max(1, Math.ceil((Number.isFinite(seconds) && seconds > 0 ? seconds : 900) / 60)),
        };
      }
      return { kind: 'failed' };
    }
  }

  /** Sets Do Not Disturb, Make Up Room or neither; returns whether it was saved. */
  async setPrivacy(state: RoomPrivacyState): Promise<boolean> {
    try {
      this.privacySignal.set((await this.api.invoke(setMyPrivacy, { body: { state } })).state as RoomPrivacyState);
      return true;
    } catch {
      return false;
    }
  }

  private async loadRequests(): Promise<void> {
    try {
      this.requestsSignal.set(await this.api.invoke(listMyRequests));
      this.failedSignal.set(false);
    } catch {
      this.failedSignal.set(this.requestsSignal() === null);
    }
  }

  private async loadPrivacy(): Promise<void> {
    try {
      this.privacySignal.set((await this.api.invoke(getMyPrivacy)).state as RoomPrivacyState);
    } catch {
      // The privacy card stays as it was; the requests list shows the failure.
    }
  }
}

function isOpen(status: string): boolean {
  return status === 'Received' || status === 'InProgress';
}
