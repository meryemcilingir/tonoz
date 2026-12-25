import { ChangeDetectionStrategy, Component, computed, inject, OnInit } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  formatHotelTime,
  formatStayDate,
  GuestDiningStore,
  GuestRequestsStore,
  GuestStayStore,
} from '@hos/guest/data-access';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';
import { RoomPrivacyCard } from './room-privacy-card';

/** The guest's home: welcome, room, stay dates and the check-out time, with the way to the hotel information. */
@Component({
  selector: 'hos-guest-home',
  imports: [TranslocoPipe, RouterLink, RoomPrivacyCard],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @switch (store.status()) {
      @case ('loaded') {
        @let stay = store.stay()!;
        @let hotel = store.hotel()!;
        <h1 class="m-0 font-hos-brand text-hos-2xl font-semibold" data-testid="guest-greeting">
          {{ 'home.greeting' | transloco: { hotel: hotel.name } }}
        </h1>
        <section
          class="flex flex-col gap-3 rounded-hos-lg border border-hos-border bg-hos-surface p-5"
          aria-labelledby="stay-heading"
        >
          <h2 class="m-0 text-hos-lg font-semibold" id="stay-heading">{{ 'home.stay' | transloco }}</h2>
          @if (stay.roomNumber) {
            <p class="m-0 text-hos-xl font-semibold" data-testid="guest-room">
              {{ 'home.room' | transloco: { number: stay.roomNumber } }}
            </p>
          }
          <dl class="m-0 grid grid-cols-[auto_1fr] gap-x-6 gap-y-2 text-hos-base">
            <dt class="text-hos-text-secondary">{{ 'home.arrival' | transloco }}</dt>
            <dd class="m-0">{{ arrival() }}</dd>
            <dt class="text-hos-text-secondary">{{ 'home.departure' | transloco }}</dt>
            <dd class="m-0" data-testid="guest-departure">{{ departure() }}</dd>
          </dl>
          <p class="m-0 text-hos-sm text-hos-text-secondary">
            {{ 'home.checkOut' | transloco: { time: checkOutTime() } }}
          </p>
        </section>
        <a
          routerLink="/requests"
          class="flex min-h-hos-touch items-center justify-between rounded-hos-lg border border-hos-tenant-accent bg-hos-surface px-5 py-3 text-hos-base font-semibold text-hos-text-primary no-underline hover:bg-hos-surface-hover"
          data-testid="guest-requests-link"
        >
          <span class="flex flex-col">
            {{ 'home.requests' | transloco }}
            @if (requests.open().length > 0) {
              <span class="text-hos-sm font-normal text-hos-text-secondary">
                {{ 'home.openRequests' | transloco: { count: requests.open().length } }}
              </span>
            }
          </span>
          <span aria-hidden="true" class="rtl:rotate-180">›</span>
        </a>
        <a
          routerLink="/room-service"
          class="flex min-h-hos-touch items-center justify-between rounded-hos-lg border border-hos-border bg-hos-surface px-5 py-3 text-hos-base font-semibold text-hos-text-primary no-underline hover:bg-hos-surface-hover"
          data-testid="guest-room-service-link"
        >
          <span class="flex flex-col">
            {{ 'home.roomService' | transloco }}
            @if (dining.openOrders().length > 0) {
              <span class="text-hos-sm font-normal text-hos-text-secondary">
                {{ 'home.openOrders' | transloco: { count: dining.openOrders().length } }}
              </span>
            }
          </span>
          <span aria-hidden="true" class="rtl:rotate-180">›</span>
        </a>
        <hos-guest-room-privacy />
        <a
          routerLink="/hotel"
          class="flex min-h-hos-touch items-center justify-between rounded-hos-lg border border-hos-border bg-hos-surface px-5 py-3 text-hos-base font-medium text-hos-text-primary no-underline hover:bg-hos-surface-hover"
        >
          {{ 'home.hotelInfo' | transloco }}
          <span aria-hidden="true" class="rtl:rotate-180">›</span>
        </a>
        <a
          routerLink="/privacy"
          class="flex min-h-hos-touch items-center justify-between rounded-hos-lg border border-hos-border bg-hos-surface px-5 py-3 text-hos-base font-medium text-hos-text-primary no-underline hover:bg-hos-surface-hover"
        >
          {{ 'home.privacy' | transloco }}
          <span aria-hidden="true" class="rtl:rotate-180">›</span>
        </a>
      }
      @case ('failed') {
        <section class="flex flex-col gap-3 rounded-hos-lg border border-hos-border bg-hos-surface p-6" role="alert">
          <p class="m-0 text-hos-base">{{ 'home.loadFailed' | transloco }}</p>
          <button
            type="button"
            class="min-h-hos-touch self-start rounded-hos-md bg-hos-tenant-accent px-4 font-semibold text-hos-tenant-on-accent"
            (click)="store.load()"
          >
            {{ 'common.retry' | transloco }}
          </button>
        </section>
      }
      @default {
        <div
          class="h-48 animate-pulse rounded-hos-lg bg-hos-skeleton motion-reduce:animate-none"
          role="status"
          [attr.aria-label]="'common.loading' | transloco"
        ></div>
      }
    }
  `,
})
export class HomePage implements OnInit {
  protected readonly store = inject(GuestStayStore);
  protected readonly requests = inject(GuestRequestsStore);
  protected readonly dining = inject(GuestDiningStore);
  private readonly language = inject(LanguageService);

  protected readonly arrival = computed(() => this.date(this.store.stay()?.arrival));
  protected readonly departure = computed(() => this.date(this.store.stay()?.expectedDeparture));
  protected readonly checkOutTime = computed(() => this.time(this.store.hotel()?.checkOutTime));

  ngOnInit(): void {
    void this.store.ensureLoaded();
    void this.requests.start();
    void this.dining.start(this.language.current());
  }

  private date(value: string | undefined): string {
    return value ? formatStayDate(value, this.language.current()) : '';
  }

  private time(value: string | undefined): string {
    return value ? formatHotelTime(value, this.language.current()) : '';
  }
}
