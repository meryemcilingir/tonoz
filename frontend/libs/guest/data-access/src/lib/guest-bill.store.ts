import { inject, Injectable, signal } from '@angular/core';
import { Api, getMyFolio, GuestFolioResponse } from '@hos/shared/api-client';
import { RealtimeConnection } from '@hos/shared/realtime';

/** Realtime hint of Billing to the guest's stay group (task 3.5): an entry was posted to the bill. */
export const FOLIO_CHANGED = 'billing.folio-changed';

/**
 * The guest's bill (task 3.5), kept live through the guest hub: a room-service charge appears the moment the order is
 * delivered, its reversal when it is cancelled. Every hint reloads from the API (realtime.md §1), as does a reconnect.
 */
@Injectable({ providedIn: 'root' })
export class GuestBillStore {
  private readonly api = inject(Api);
  private readonly realtime = inject(RealtimeConnection);
  private readonly billSignal = signal<GuestFolioResponse | null>(null);
  private readonly statusSignal = signal<'loading' | 'loaded' | 'empty' | 'failed'>('loading');
  private listening = false;

  readonly bill = this.billSignal.asReadonly();
  readonly status = this.statusSignal.asReadonly();

  /** Loads the bill and starts listening (idempotent). */
  async start(): Promise<void> {
    if (!this.listening) {
      this.listening = true;
      this.realtime.onMessage(FOLIO_CHANGED, () => void this.load());
      this.realtime.onReconnected(() => void this.load());
      void this.realtime.start();
    }
    await this.load();
  }

  async load(): Promise<void> {
    try {
      this.billSignal.set(await this.api.invoke(getMyFolio));
      this.statusSignal.set('loaded');
    } catch (error) {
      // 404: the bill opens a moment after check-in — nothing on it yet.
      const notFound = typeof error === 'object' && error !== null && 'status' in error && error.status === 404;
      if (this.billSignal() === null) {
        this.statusSignal.set(notFound ? 'empty' : 'failed');
      }
    }
  }
}
