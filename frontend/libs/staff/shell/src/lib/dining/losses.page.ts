import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, resource } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, listDiningLosses, OrderResponse } from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';
import { RealtimeConnection } from '@hos/shared/realtime';
import { EmptyStateComponent, IconComponent, LoadErrorComponent, MatButton, MatProgressBar } from '@hos/shared/ui';
import { formatDate, formatMoney } from '@hos/shared/util';
import { ORDERS_CHANGED } from './dining.store';

/** Losses of one business day, newest day first. */
interface LossDay {
  readonly date: string;
  readonly orders: readonly OrderResponse[];
  readonly total: string;
}

/**
 * Losses (task 3.12; D7, ADR-0027/0028): food the kitchen prepared that never reached a bill — the guest left before it
 * was delivered, or a delivered order was cancelled after a complaint — by business day with the day's total, so the F&B
 * manager sees what room service lost and why.
 */
@Component({
  selector: 'hos-losses-page',
  imports: [
    TranslocoPipe,
    RouterLink,
    IconComponent,
    EmptyStateComponent,
    LoadErrorComponent,
    MatButton,
    MatProgressBar,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-5xl flex-col gap-6 p-4 md:p-6">
      <header>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'dining.losses.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'dining.losses.subtitle' | transloco }}</p>
        <!-- Also the page's keyboard entry: a scrolled list of losses has nothing else to focus (axe, 360 px). -->
        <a mat-button routerLink="/dining/report" class="mt-2">
          <hos-icon matButtonIcon name="monitoring" size="sm" />{{ 'dining.losses.report' | transloco }}
        </a>
      </header>

      @if (losses.error() && !losses.hasValue()) {
        <hos-load-error [message]="'dining.loadFailed' | transloco" (retry)="losses.reload()" />
      } @else if (!losses.hasValue()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else if (days().length === 0) {
        <hos-empty-state icon="savings" [title]="'dining.losses.empty' | transloco" />
      } @else {
        @for (day of days(); track day.date) {
          <section class="flex flex-col gap-2" [attr.aria-labelledby]="'loss-day-' + day.date">
            <h2 [id]="'loss-day-' + day.date" class="m-0 flex flex-wrap items-baseline gap-2 text-hos-lg font-semibold">
              {{ dateText(day.date) }}
              <span class="text-hos-sm font-normal text-hos-text-secondary">
                {{ 'dining.losses.dayTotal' | transloco: { total: day.total, count: day.orders.length } }}
              </span>
            </h2>
            <ul class="m-0 flex list-none flex-col gap-2 p-0">
              @for (order of day.orders; track order.id) {
                <li
                  class="flex flex-wrap items-center gap-3 rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3"
                >
                  <span class="data-text font-semibold">{{ order.roomNumber }}</span>
                  <span class="min-w-0 flex-1">{{ items(order) }}</span>
                  <span class="text-hos-sm text-hos-text-secondary">{{
                    'dining.report.reasons.' + (order.endReason ?? 'GuestDeparted') | transloco
                  }}</span>
                  <span class="data-text font-semibold">{{ money(order) }}</span>
                </li>
              }
            </ul>
          </section>
        }
      }
    </div>
  `,
})
export class LossesPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly language = inject(LanguageService);

  protected readonly losses = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(listDiningLosses),
  });

  protected readonly days = computed<LossDay[]>(() => {
    const byDay = new Map<string, OrderResponse[]>();
    for (const order of this.losses.value() ?? []) {
      byDay.set(order.businessDate, [...(byDay.get(order.businessDate) ?? []), order]);
    }
    return [...byDay.entries()]
      .sort(([a], [b]) => b.localeCompare(a))
      .map(([date, orders]) => {
        const currency = orders[0]?.total.currency ?? 'EUR';
        // Sums in minor units (cents): amounts travel as decimal strings, never as binary floating point.
        const cents = orders.reduce((sum, order) => sum + Math.round(Number(order.total.amount) * 100), 0);
        return {
          date,
          orders,
          total: formatMoney((cents / 100).toFixed(2), currency, this.language.current()),
        };
      });
  });

  constructor() {
    const realtime = inject(RealtimeConnection);
    const offs = [
      realtime.onMessage(ORDERS_CHANGED, () => this.losses.reload()),
      realtime.onReconnected(() => this.losses.reload()),
    ];
    inject(DestroyRef).onDestroy(() => offs.forEach((off) => off()));
  }

  protected dateText(date: string): string {
    return formatDate(date, this.language.current());
  }

  protected money(order: OrderResponse): string {
    return formatMoney(order.total.amount, order.total.currency, this.language.current());
  }

  protected items(order: OrderResponse): string {
    return order.lines.map((line) => `${line.quantity} × ${line.name}`).join(', ');
  }
}
