import { ChangeDetectionStrategy, Component, computed, inject, OnInit } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HotelClock } from '@hos/shared/auth';
import { formatHotelTime, GuestStayStore } from '@hos/guest/data-access';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';

/** Hotel information: the hotel's name, its check-in and check-out times and its local time zone. */
@Component({
  selector: 'hos-guest-hotel',
  imports: [TranslocoPipe, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <a routerLink="/" class="self-start text-hos-sm text-hos-text-secondary">
      <span aria-hidden="true" class="inline-block rtl:rotate-180">‹</span> {{ 'hotel.back' | transloco }}
    </a>
    <h1 class="m-0 font-hos-brand text-hos-2xl font-semibold">{{ 'hotel.title' | transloco }}</h1>
    @if (store.hotel(); as hotel) {
      <section
        class="flex flex-col gap-3 rounded-hos-lg border border-hos-border bg-hos-surface p-5"
        aria-labelledby="hotel-name"
      >
        <h2 class="m-0 text-hos-lg font-semibold" id="hotel-name">{{ hotel.name }}</h2>
        <dl class="m-0 grid grid-cols-[auto_1fr] gap-x-6 gap-y-2 text-hos-base">
          <dt class="text-hos-text-secondary">{{ 'hotel.checkIn' | transloco }}</dt>
          <dd class="m-0" data-testid="hotel-check-in">{{ checkIn() }}</dd>
          <dt class="text-hos-text-secondary">{{ 'hotel.checkOut' | transloco }}</dt>
          <dd class="m-0" data-testid="hotel-check-out">{{ checkOut() }}</dd>
          <dt class="text-hos-text-secondary">{{ 'hotel.localTime' | transloco }}</dt>
          <dd class="m-0">{{ localTime() }}</dd>
        </dl>
      </section>
    } @else if (store.status() === 'failed') {
      <p class="m-0 text-hos-base" role="alert">{{ 'home.loadFailed' | transloco }}</p>
    } @else {
      <div
        class="h-40 animate-pulse rounded-hos-lg bg-hos-skeleton motion-reduce:animate-none"
        role="status"
        [attr.aria-label]="'common.loading' | transloco"
      ></div>
    }
  `,
})
export class HotelPage implements OnInit {
  protected readonly store = inject(GuestStayStore);
  private readonly language = inject(LanguageService);
  private readonly clock = inject(HotelClock);

  protected readonly checkIn = computed(() => this.time(this.store.hotel()?.checkInTime));
  protected readonly checkOut = computed(() => this.time(this.store.hotel()?.checkOutTime));
  /** The hotel's current time, so a guest from another time zone reads the times above correctly. */
  protected readonly localTime = computed(() => {
    const zone = this.store.hotel()?.timeZoneId;
    return zone
      ? new Intl.DateTimeFormat(this.language.current(), { hour: 'numeric', minute: '2-digit', timeZone: zone }).format(
          new Date(this.clock.now()),
        )
      : '';
  });

  ngOnInit(): void {
    void this.store.ensureLoaded();
  }

  private time(value: string | undefined): string {
    return value ? formatHotelTime(value, this.language.current()) : '';
  }
}
