import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { HotelClock } from '@hos/shared/auth';
import { OrderResponse } from '@hos/shared/api-client';
import { LanguageService, TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
  EmptyStateComponent,
  IconComponent,
  LoadErrorComponent,
  MatButton,
  MatProgressBar,
  MatSnackBar,
} from '@hos/shared/ui';
import { formatMoney, problemCode } from '@hos/shared/util';
import { AllergyPanelComponent } from './allergy-panel.component';
import { DiningOrdersStore, minutesSince, OrderAction } from './dining.store';

const TICK_MS = 30_000;

/**
 * The runner list (task 3.4, apps-pages-and-flows.md: "ready orders → picked up → delivered"), phone first: the room
 * number, what to bring, the allergies in full (ADR-0027 §2) and one large button per step. Delivery posts the charge
 * to the room (D3).
 */
@Component({
  selector: 'hos-runner-page',
  imports: [
    TranslocoPipe,
    IconComponent,
    EmptyStateComponent,
    LoadErrorComponent,
    MatButton,
    MatProgressBar,
    AllergyPanelComponent,
  ],
  providers: [DiningOrdersStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-3xl flex-col gap-4 p-4 md:p-6">
      <header>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'dining.runner.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'dining.runner.subtitle' | transloco }}</p>
      </header>
      @switch (store.status()) {
        @case ('loading') {
          <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
        }
        @case ('error') {
          <hos-load-error [message]="'dining.loadFailed' | transloco" (retry)="store.load()" />
        }
        @default {
          @for (group of groups(); track group.key) {
            <section class="flex flex-col gap-2" [attr.aria-labelledby]="'runner-' + group.key">
              <h2 [id]="'runner-' + group.key" class="m-0 flex items-center gap-2 text-hos-md font-semibold">
                {{ group.title | transloco }}
                <span class="data-text text-hos-sm font-normal text-hos-text-secondary">{{ group.orders.length }}</span>
              </h2>
              @if (group.orders.length === 0) {
                <p class="m-0 text-hos-sm text-hos-text-secondary">{{ group.empty | transloco }}</p>
              }
              @for (order of group.orders; track order.id) {
                <article
                  class="flex flex-col gap-3 rounded-hos-md border border-hos-border bg-hos-surface p-4"
                  [attr.data-order-room]="order.roomNumber"
                  [attr.aria-label]="'dining.kitchen.ticketLabel' | transloco: { room: order.roomNumber ?? '' }"
                >
                  <div class="flex items-start justify-between gap-2">
                    <span class="data-text text-hos-2xl font-bold">{{ order.roomNumber }}</span>
                    <span class="flex flex-col items-end text-hos-sm text-hos-text-secondary">
                      <span class="status-inline">
                        <hos-icon name="timer" size="sm" variant="status" />{{
                          'dining.runner.readySince' | transloco: { minutes: since(order.readyAt ?? order.placedAt) }
                        }}
                      </span>
                      <span>{{ money(order) }}</span>
                    </span>
                  </div>
                  <hos-allergy-panel [allergies]="order.allergies" />
                  <ul class="m-0 flex list-none flex-col gap-1 p-0 text-hos-base">
                    @for (line of order.lines; track $index) {
                      <li>
                        <span class="font-semibold">{{ line.quantity }} ×</span> {{ line.name }}
                      </li>
                    }
                  </ul>
                  @if (order.status === 'Ready') {
                    <button
                      mat-flat-button
                      type="button"
                      class="min-h-hos-touch"
                      [disabled]="store.busyId() === order.id"
                      (click)="act('pickUp', order)"
                      [attr.aria-label]="'dining.runner.pickUpRoom' | transloco: { room: order.roomNumber ?? '' }"
                      data-action="pickUp"
                    >
                      {{ 'dining.actions.pickUp' | transloco }}
                    </button>
                  } @else {
                    <button
                      mat-flat-button
                      type="button"
                      class="min-h-hos-touch"
                      [disabled]="store.busyId() === order.id"
                      (click)="act('deliver', order)"
                      [attr.aria-label]="'dining.runner.deliveredRoom' | transloco: { room: order.roomNumber ?? '' }"
                      data-action="deliver"
                    >
                      {{ 'dining.actions.deliver' | transloco }}
                    </button>
                  }
                </article>
              }
            </section>
          }
          @if (store.ready().length === 0 && store.onTheWay().length === 0) {
            <hos-empty-state icon="restaurant" [title]="'dining.runner.none' | transloco" />
          }
        }
      }
    </div>
  `,
})
export class RunnerPage {
  protected readonly store = inject(DiningOrdersStore);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly clock = inject(HotelClock);
  private readonly now = signal(this.clock.now());

  protected groups() {
    return [
      { key: 'ready', title: 'dining.runner.ready', empty: 'dining.runner.noneReady', orders: this.store.ready() },
      {
        key: 'onTheWay',
        title: 'dining.runner.onTheWay',
        empty: 'dining.runner.noneOnTheWay',
        orders: this.store.onTheWay(),
      },
    ];
  }

  constructor() {
    const timer = setInterval(() => this.now.set(this.clock.now()), TICK_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  protected since(instant: string): number {
    return minutesSince(instant, this.now());
  }

  protected money(order: OrderResponse): string {
    return formatMoney(order.total.amount, order.total.currency, this.language.current());
  }

  protected async act(action: OrderAction, order: OrderResponse): Promise<void> {
    try {
      await this.store.act(action, order.id);
    } catch (error) {
      const code = problemCode(error);
      const key =
        code === 'dining.invalid_order_transition' || code === 'dining.order_changed'
          ? `dining.errors.${code}`
          : 'dining.errors.general';
      this.snackBar.open(this.transloco.translate(key), undefined, { duration: 5000 });
    }
  }
}
