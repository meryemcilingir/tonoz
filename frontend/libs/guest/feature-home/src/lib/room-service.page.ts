import { ChangeDetectionStrategy, Component, computed, effect, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  formatHotelInstant,
  GuestDiningStore,
  GuestStayStore,
  MAX_QUANTITY,
  OrderOutcome,
} from '@hos/guest/data-access';
import { GuestMenuItemResponse, MoneyDto } from '@hos/shared/api-client';
import { LanguageService, TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import { formatMoney } from '@hos/shared/util';

/**
 * Room service (task 3.4): the menu in the guest's language with the EU allergens of every dish, a cart, and the guest's
 * orders — live. Safety (owner, 2026-12-25): the menu always asks guests to tell staff about allergies; a dish with one
 * of the guest's recorded allergens is marked and needs a confirmation before ordering, but is never blocked, and the
 * absence of a mark never says a dish is safe.
 */
@Component({
  selector: 'hos-guest-room-service',
  imports: [TranslocoPipe, RouterLink, FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <a routerLink="/" class="self-start text-hos-sm text-hos-text-secondary">
      <span aria-hidden="true" class="inline-block rtl:rotate-180">‹</span> {{ 'hotel.back' | transloco }}
    </a>
    <h1 class="m-0 font-hos-brand text-hos-2xl font-semibold">{{ 'roomService.title' | transloco }}</h1>
    <p class="m-0 rounded-hos-md bg-hos-warning-bg p-3 text-hos-base" role="note" data-testid="allergy-notice">
      {{ 'roomService.allergyNotice' | transloco }}
    </p>
    @if (dining.myAllergens().length > 0) {
      <p class="m-0 text-hos-sm text-hos-text-secondary" data-testid="my-allergens">
        {{ 'roomService.myAllergens' | transloco: { allergens: allergenList(myCodes()) } }}
      </p>
    }

    @if (dining.menu(); as menu) {
      @if (menu.outlets.length === 0) {
        <p class="m-0 text-hos-base text-hos-text-secondary">{{ 'roomService.none' | transloco }}</p>
      }
      @for (outlet of menu.outlets; track outlet.id) {
        @for (section of outlet.sections; track section.id) {
          <section class="flex flex-col gap-2" [attr.aria-labelledby]="'section-' + section.id">
            <h2 class="m-0 text-hos-lg font-semibold" [id]="'section-' + section.id">{{ section.name }}</h2>
            <ul class="m-0 flex list-none flex-col gap-2 p-0">
              @for (item of section.items; track item.id) {
                <li
                  class="flex flex-col gap-2 rounded-hos-lg border border-hos-border bg-hos-surface p-4"
                  [attr.data-menu-item]="item.id"
                >
                  <div class="flex items-start justify-between gap-3">
                    <div class="flex min-w-0 flex-col gap-1">
                      <span class="font-semibold">{{ item.name }}</span>
                      @if (item.description) {
                        <span class="text-hos-sm text-hos-text-secondary">{{ item.description }}</span>
                      }
                    </div>
                    <span class="shrink-0 font-semibold" data-testid="item-price">{{ money(item.price) }}</span>
                  </div>
                  @if (item.allergens.length > 0) {
                    <p class="m-0 text-hos-xs text-hos-text-secondary" data-testid="item-allergens">
                      {{ 'roomService.contains' | transloco: { allergens: allergenList(item.allergens) } }}
                    </p>
                  }
                  @if (dining.matches(item); as hit) {
                    @if (hit.length > 0) {
                      <p
                        class="m-0 rounded-hos-sm bg-hos-danger-bg px-3 py-2 text-hos-sm text-hos-danger"
                        data-testid="item-allergy-warning"
                      >
                        <span aria-hidden="true">⚠</span>
                        {{ 'roomService.yourAllergy' | transloco: { allergens: allergenList(hit) } }}
                      </p>
                    }
                  }
                  <div class="flex items-center justify-between gap-3">
                    @if (item.available) {
                      <span class="text-hos-sm text-hos-text-secondary">
                        @if (quantity(item) > 0) {
                          {{ 'roomService.inCart' | transloco: { count: quantity(item) } }}
                        }
                      </span>
                      <button
                        type="button"
                        class="min-h-hos-touch rounded-hos-md bg-hos-tenant-accent px-4 font-semibold text-hos-tenant-on-accent disabled:opacity-60"
                        [disabled]="quantity(item) >= max"
                        (click)="dining.add(item)"
                        [attr.aria-label]="'roomService.addNamed' | transloco: { name: item.name }"
                        data-testid="add-item"
                      >
                        {{ 'roomService.add' | transloco }}
                      </button>
                    } @else {
                      <span class="text-hos-sm font-medium text-hos-text-secondary" data-testid="item-unavailable">
                        {{ 'roomService.unavailable' | transloco }}
                      </span>
                    }
                  </div>
                </li>
              }
            </ul>
          </section>
        }
      }

      @if (dining.cart().length > 0) {
        <section
          class="sticky bottom-0 flex flex-col gap-3 rounded-hos-lg border border-hos-border bg-hos-surface p-5 shadow-hos-md"
          aria-labelledby="cart-heading"
          data-testid="cart"
        >
          <h2 class="m-0 text-hos-lg font-semibold" id="cart-heading">{{ 'roomService.cart' | transloco }}</h2>
          <ul class="m-0 flex list-none flex-col gap-2 p-0">
            @for (line of dining.cart(); track line.item.id) {
              <li class="flex items-center justify-between gap-3" [attr.data-cart-line]="line.item.id">
                <span class="min-w-0">
                  {{ line.item.name }}
                  @if (!line.item.available) {
                    <span class="block text-hos-xs text-hos-danger">{{ 'roomService.unavailable' | transloco }}</span>
                  }
                </span>
                <span class="flex shrink-0 items-center gap-2">
                  <button
                    type="button"
                    class="size-hos-touch rounded-hos-md border border-hos-border"
                    (click)="dining.setQuantity(line.item, line.quantity - 1)"
                    [attr.aria-label]="'roomService.less' | transloco: { name: line.item.name }"
                  >
                    −
                  </button>
                  <span class="min-w-6 text-center" aria-live="polite">{{ line.quantity }}</span>
                  <button
                    type="button"
                    class="size-hos-touch rounded-hos-md border border-hos-border disabled:opacity-60"
                    [disabled]="line.quantity >= max"
                    (click)="dining.setQuantity(line.item, line.quantity + 1)"
                    [attr.aria-label]="'roomService.more' | transloco: { name: line.item.name }"
                  >
                    +
                  </button>
                </span>
              </li>
            }
          </ul>
          <p class="m-0 flex justify-between font-semibold">
            <span>{{ 'roomService.total' | transloco }}</span
            ><span data-testid="cart-total">{{ cartTotal() }}</span>
          </p>
          <p class="m-0 text-hos-xs text-hos-text-muted">{{ 'roomService.chargedToRoom' | transloco }}</p>
          <label class="flex flex-col gap-1" for="order-notes">
            <span class="text-hos-sm font-medium">{{ 'roomService.notes' | transloco }}</span>
            <textarea
              id="order-notes"
              name="notes"
              rows="2"
              maxlength="300"
              class="rounded-hos-md border border-hos-border-control bg-hos-bg p-3 text-hos-base text-hos-text-primary"
              [(ngModel)]="notes"
            ></textarea>
          </label>
          @if (confirming()) {
            <div
              class="flex flex-col gap-2 rounded-hos-md bg-hos-danger-bg p-3"
              role="alertdialog"
              aria-labelledby="allergy-confirm"
            >
              <p class="m-0 text-hos-sm text-hos-danger" id="allergy-confirm" data-testid="allergy-confirm">
                {{ 'roomService.confirmAllergy' | transloco: { items: warnedItems() } }}
              </p>
              <div class="flex flex-wrap gap-2">
                <button
                  type="button"
                  class="min-h-hos-touch rounded-hos-md bg-hos-tenant-accent px-4 font-semibold text-hos-tenant-on-accent"
                  (click)="place(true)"
                  data-testid="order-anyway"
                >
                  {{ 'roomService.orderAnyway' | transloco }}
                </button>
                <button
                  type="button"
                  class="min-h-hos-touch rounded-hos-md border border-hos-border px-4"
                  (click)="confirming.set(false)"
                >
                  {{ 'roomService.changeOrder' | transloco }}
                </button>
              </div>
            </div>
          } @else {
            <button
              type="button"
              class="min-h-hos-touch rounded-hos-md bg-hos-tenant-accent px-5 font-semibold text-hos-tenant-on-accent disabled:opacity-60"
              [disabled]="busy() || !canOrder()"
              (click)="place(false)"
              data-testid="place-order"
            >
              {{ 'roomService.order' | transloco }}
            </button>
          }
        </section>
      }

      @switch (outcome()?.kind) {
        @case ('placed') {
          <p class="m-0 text-hos-sm" role="status">{{ 'roomService.placed' | transloco }}</p>
        }
        @case ('unavailable') {
          <p class="m-0 rounded-hos-md bg-hos-warning-bg p-3 text-hos-sm" role="alert" data-testid="order-unavailable">
            {{ 'roomService.nowUnavailable' | transloco: { items: unavailableItems() } }}
          </p>
        }
        @case ('failed') {
          <p class="m-0 text-hos-sm text-hos-danger" role="alert">{{ 'roomService.failed' | transloco }}</p>
        }
      }
    } @else if (dining.failed()) {
      <section class="flex flex-col gap-3 rounded-hos-lg border border-hos-border bg-hos-surface p-6" role="alert">
        <p class="m-0 text-hos-base">{{ 'roomService.loadFailed' | transloco }}</p>
        <button
          type="button"
          class="min-h-hos-touch self-start rounded-hos-md bg-hos-tenant-accent px-4 font-semibold text-hos-tenant-on-accent"
          (click)="dining.reload()"
        >
          {{ 'common.retry' | transloco }}
        </button>
      </section>
    } @else {
      <div
        class="h-32 animate-pulse rounded-hos-lg bg-hos-skeleton motion-reduce:animate-none"
        role="status"
        [attr.aria-label]="'common.loading' | transloco"
      ></div>
    }

    @if (dining.orders(); as orders) {
      @if (orders.length > 0) {
        <section class="flex flex-col gap-3" aria-labelledby="my-orders-heading" aria-live="polite">
          <h2 class="m-0 text-hos-lg font-semibold" id="my-orders-heading">{{ 'roomService.mine' | transloco }}</h2>
          <ul class="m-0 flex list-none flex-col gap-2 p-0">
            @for (order of orders; track order.id) {
              <li
                class="flex flex-col gap-1 rounded-hos-lg border border-hos-border bg-hos-surface p-4"
                [attr.data-order]="order.id"
              >
                <div class="flex items-center justify-between gap-3">
                  <span class="font-medium">{{ summary(order.lines) }}</span>
                  <span class="text-hos-sm font-semibold" data-testid="order-status">
                    {{ 'roomService.status.' + order.status | transloco }}
                  </span>
                </div>
                @if (order.status === 'Rejected' || order.status === 'Cancelled') {
                  <p class="m-0 text-hos-sm text-hos-text-secondary" data-testid="order-ended">
                    {{ 'roomService.ended.' + (order.endReason ?? 'Kitchen') | transloco }}
                  </p>
                }
                <p class="m-0 flex justify-between text-hos-xs text-hos-text-muted">
                  <span>{{ 'roomService.orderedAt' | transloco: { time: at(order.placedAt) } }}</span>
                  <span>{{ money(order.total) }}</span>
                </p>
                @if (order.canCancel) {
                  <button
                    type="button"
                    class="min-h-hos-touch self-start rounded-hos-md border border-hos-border px-4 text-hos-sm"
                    (click)="cancel(order.id)"
                    data-testid="cancel-order"
                  >
                    {{ 'roomService.cancel' | transloco }}
                  </button>
                }
              </li>
            }
          </ul>
        </section>
      }
    }
  `,
})
export class RoomServicePage implements OnInit {
  protected readonly dining = inject(GuestDiningStore);
  private readonly stay = inject(GuestStayStore);
  private readonly language = inject(LanguageService);
  private readonly transloco = inject(TranslocoService);

  protected readonly max = MAX_QUANTITY;
  protected readonly notes = signal('');
  protected readonly busy = signal(false);
  protected readonly confirming = signal(false);
  protected readonly outcome = signal<OrderOutcome | null>(null);
  protected readonly myCodes = computed(() => this.dining.myAllergens().map((allergen) => allergen.allergen));
  protected readonly canOrder = computed(() => this.dining.cart().some((line) => line.item.available));
  protected readonly cartTotal = computed(() => {
    const lines = this.dining.cart().filter((line) => line.item.available);
    const currency = lines[0]?.item.price.currency;
    const cents = lines.reduce(
      (sum, line) => sum + Math.round(Number(line.item.price.amount) * 100) * line.quantity,
      0,
    );
    return currency ? formatMoney((cents / 100).toFixed(2), currency, this.language.current()) : '';
  });
  protected readonly warnedItems = computed(() =>
    this.dining
      .cartWarnings()
      .map((entry) => entry.line.item.name)
      .join(', '),
  );
  protected readonly unavailableItems = computed(() => {
    const outcome = this.outcome();
    return outcome?.kind === 'unavailable' ? outcome.items.join(', ') : '';
  });

  /** One key per user action: a retry of the same tap (flaky Wi-Fi) is answered once by the server. */
  private key: string | null = null;

  constructor() {
    // A language switch reloads the menu in the new language.
    effect(() => void this.dining.useLanguage(this.language.current()));
  }

  ngOnInit(): void {
    void this.stay.ensureLoaded();
    void this.dining.start(this.language.current());
  }

  protected quantity(item: GuestMenuItemResponse): number {
    return this.dining.cart().find((line) => line.item.id === item.id)?.quantity ?? 0;
  }

  protected async place(confirmed: boolean): Promise<void> {
    const outlet = this.dining.menu()?.outlets[0];
    if (!outlet || this.busy() || !this.canOrder()) {
      return;
    }

    if (!confirmed && this.dining.cartWarnings().length > 0) {
      this.confirming.set(true);
      return;
    }

    this.confirming.set(false);
    this.busy.set(true);
    this.key ??= crypto.randomUUID();
    const outcome = await this.dining.place(outlet.id, this.notes(), this.key);
    this.outcome.set(outcome);
    if (outcome.kind === 'placed') {
      this.notes.set('');
    }
    this.key = null;
    this.busy.set(false);
  }

  protected async cancel(orderId: string): Promise<void> {
    if (!(await this.dining.cancel(orderId))) {
      this.outcome.set({ kind: 'failed' });
    }
  }

  protected allergenList(codes: readonly string[]): string {
    return codes.map((code) => this.label(`allergens.${code}`)).join(', ');
  }

  protected summary(lines: readonly { name: string; quantity: number }[]): string {
    return lines.map((line) => (line.quantity > 1 ? `${line.quantity} × ${line.name}` : line.name)).join(', ');
  }

  protected money(price: MoneyDto): string {
    return formatMoney(price.amount, price.currency, this.language.current());
  }

  protected at(instant: string): string {
    const zone = this.stay.hotel()?.timeZoneId;
    return zone ? formatHotelInstant(instant, zone, this.language.current()) : '';
  }

  private label(key: string): string {
    return this.transloco.translate(key);
  }
}
