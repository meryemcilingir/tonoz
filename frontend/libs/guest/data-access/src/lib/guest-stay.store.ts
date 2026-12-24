import { computed, inject, Injectable, signal } from '@angular/core';
import { Api, getGuestHotel, getGuestStay, GuestHotelResponse, GuestStayResponse } from '@hos/shared/api-client';
import { ThemeService } from '@hos/shared/design-tokens';

/** The guest's stay and hotel, loaded once per session; the hotel's accent colour is applied (contrast-checked). */
@Injectable({ providedIn: 'root' })
export class GuestStayStore {
  private readonly api = inject(Api);
  private readonly theme = inject(ThemeService);
  private readonly staySignal = signal<GuestStayResponse | null>(null);
  private readonly hotelSignal = signal<GuestHotelResponse | null>(null);
  private readonly statusSignal = signal<'idle' | 'loading' | 'loaded' | 'failed'>('idle');

  readonly stay = this.staySignal.asReadonly();
  readonly hotel = this.hotelSignal.asReadonly();
  readonly status = this.statusSignal.asReadonly();
  readonly hotelName = computed(() => this.hotelSignal()?.name ?? null);

  async load(): Promise<void> {
    this.statusSignal.set('loading');
    try {
      const [stay, hotel] = await Promise.all([this.api.invoke(getGuestStay), this.api.invoke(getGuestHotel)]);
      this.staySignal.set(stay);
      this.hotelSignal.set(hotel);
      this.theme.setTenantAccent(
        hotel.accentLight ? { light: hotel.accentLight, dark: hotel.accentDark ?? undefined } : null,
      );
      this.statusSignal.set('loaded');
    } catch {
      this.statusSignal.set('failed');
    }
  }

  /** Loads when nothing is loaded yet (pages share one load). */
  async ensureLoaded(): Promise<void> {
    if (this.statusSignal() === 'idle' || this.statusSignal() === 'failed') {
      await this.load();
    }
  }
}
