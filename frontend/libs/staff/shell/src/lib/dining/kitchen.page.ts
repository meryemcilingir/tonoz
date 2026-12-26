import { ChangeDetectionStrategy, Component, computed, DestroyRef, effect, inject, signal } from '@angular/core';
import { HotelClock } from '@hos/shared/auth';
import { OrderResponse, TicketResponse } from '@hos/shared/api-client';
import { TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
  EmptyStateComponent,
  IconComponent,
  LoadErrorComponent,
  MatButton,
  MatProgressBar,
  MatSnackBar,
} from '@hos/shared/ui';
import { problemCode } from '@hos/shared/util';
import { AllergyPanelComponent } from './allergy-panel.component';
import { DiningOrdersStore, minutesSince, OrderAction, TicketAction } from './dining.store';

/** A ticket with its order, as one card of the kitchen display. */
interface TicketCard {
  readonly order: OrderResponse;
  readonly ticket: TicketResponse;
}

type Column = 'new' | 'preparing' | 'ready';
type StationFilter = 'All' | 'Kitchen' | 'Bar';

const TICK_MS = 30_000;

/**
 * The kitchen display (task 3.4, apps-pages-and-flows.md: "tickets in columns (New / Preparing / Ready), timers,
 * allergen highlights, sound on new ticket, large-screen layout"). An order the kitchen has not accepted shows how long
 * is left before it is rejected automatically. Allergies are always shown in full (ADR-0027 §2).
 */
@Component({
  selector: 'hos-kitchen-page',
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
    <div class="flex flex-col gap-4 p-4 md:p-6">
      <header class="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 class="m-0 text-hos-2xl font-semibold">{{ 'dining.kitchen.title' | transloco }}</h1>
          <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'dining.kitchen.subtitle' | transloco }}</p>
        </div>
        <div class="flex flex-wrap items-center gap-2">
          <div class="flex gap-1" role="group" [attr.aria-label]="'dining.kitchen.station' | transloco">
            @for (option of stations; track option) {
              <button
                mat-stroked-button
                type="button"
                [attr.aria-pressed]="station() === option"
                [class.font-semibold]="station() === option"
                [class.border-hos-tenant-accent]="station() === option"
                (click)="station.set(option)"
              >
                {{ 'dining.station.' + option | transloco }}
              </button>
            }
          </div>
          <button
            mat-stroked-button
            type="button"
            [attr.aria-pressed]="sound()"
            (click)="toggleSound()"
            data-testid="kds-sound"
          >
            <hos-icon [name]="sound() ? 'volume_up' : 'volume_off'" size="sm" />{{
              (sound() ? 'dining.kitchen.soundOn' : 'dining.kitchen.soundOff') | transloco
            }}
          </button>
        </div>
      </header>

      @switch (store.status()) {
        @case ('loading') {
          <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
        }
        @case ('error') {
          <hos-load-error [message]="'dining.loadFailed' | transloco" (retry)="store.load()" />
        }
        @default {
          <div class="grid gap-4 lg:grid-cols-3">
            @for (column of columns; track column) {
              <section class="flex flex-col gap-3" [attr.aria-labelledby]="'kds-' + column" [attr.data-column]="column">
                <h2 [id]="'kds-' + column" class="m-0 flex items-center gap-2 text-hos-lg font-semibold">
                  {{ 'dining.kitchen.columns.' + column | transloco }}
                  <span class="data-text text-hos-sm font-normal text-hos-text-secondary">{{
                    cards()[column].length
                  }}</span>
                </h2>
                @if (cards()[column].length === 0) {
                  <p class="m-0 text-hos-sm text-hos-text-secondary">
                    {{ 'dining.kitchen.empty.' + column | transloco }}
                  </p>
                }
                @for (card of cards()[column]; track card.ticket.id) {
                  <article
                    class="flex flex-col gap-3 rounded-hos-md border border-hos-border bg-hos-surface p-4"
                    [class.border-s-4]="card.order.status === 'Placed'"
                    [class.border-s-hos-warning]="card.order.status === 'Placed'"
                    [attr.data-ticket-room]="card.order.roomNumber"
                    [attr.aria-label]="'dining.kitchen.ticketLabel' | transloco: { room: card.order.roomNumber ?? '' }"
                  >
                    <div class="flex items-start justify-between gap-2">
                      <span class="data-text text-hos-2xl font-bold">{{ card.order.roomNumber }}</span>
                      <span class="flex flex-col items-end text-hos-sm text-hos-text-secondary">
                        <span class="status-inline">
                          <hos-icon name="timer" size="sm" variant="status" />{{
                            'dining.kitchen.age' | transloco: { minutes: age(card.order) }
                          }}
                        </span>
                        @if (card.order.status === 'Placed') {
                          <span class="font-semibold text-hos-warning" data-testid="accept-by">
                            {{ 'dining.kitchen.acceptWithin' | transloco: { minutes: acceptLeft(card.order) } }}
                          </span>
                        }
                        <span>{{ 'dining.station.' + card.ticket.station | transloco }}</span>
                      </span>
                    </div>
                    <hos-allergy-panel [allergies]="card.order.allergies" />
                    <ul class="m-0 flex list-none flex-col gap-1 p-0 text-hos-lg">
                      @for (line of linesOf(card); track $index) {
                        <li>
                          <span class="font-semibold">{{ line.quantity }} ×</span> {{ line.name }}
                          @if (line.notes) {
                            <span class="block text-hos-sm text-hos-text-secondary">{{ line.notes }}</span>
                          }
                        </li>
                      }
                    </ul>
                    @if (card.order.notes) {
                      <p class="m-0 rounded-hos-sm bg-hos-surface-subtle px-3 py-2 text-hos-sm">
                        {{ card.order.notes }}
                      </p>
                    }
                    <div class="flex flex-wrap gap-2">
                      @if (card.order.status === 'Placed') {
                        <button
                          mat-flat-button
                          type="button"
                          [disabled]="busy(card)"
                          (click)="act('accept', card.order)"
                          data-action="accept"
                        >
                          {{ 'dining.actions.accept' | transloco }}
                        </button>
                        <button
                          mat-button
                          type="button"
                          [disabled]="busy(card)"
                          (click)="act('reject', card.order)"
                          data-action="reject"
                        >
                          {{ 'dining.actions.reject' | transloco }}
                        </button>
                      } @else if (card.ticket.status === 'New') {
                        <button
                          mat-flat-button
                          type="button"
                          [disabled]="busy(card)"
                          (click)="ticket('start', card)"
                          data-action="start"
                        >
                          {{ 'dining.actions.start' | transloco }}
                        </button>
                        <button
                          mat-button
                          type="button"
                          [disabled]="busy(card)"
                          (click)="act('cancel', card.order)"
                          data-action="cancel"
                        >
                          {{ 'dining.actions.cancel' | transloco }}
                        </button>
                      } @else if (card.ticket.status === 'Preparing') {
                        <button
                          mat-flat-button
                          type="button"
                          [disabled]="busy(card)"
                          (click)="ticket('ready', card)"
                          data-action="ready"
                        >
                          {{ 'dining.actions.ready' | transloco }}
                        </button>
                      } @else {
                        <span class="text-hos-sm text-hos-text-secondary">{{
                          'dining.kitchen.waitingRunner' | transloco
                        }}</span>
                      }
                    </div>
                  </article>
                }
              </section>
            }
          </div>
          @if (store.orders().length === 0) {
            <hos-empty-state icon="skillet" [title]="'dining.kitchen.none' | transloco" />
          }
        }
      }
    </div>
  `,
})
export class KitchenPage {
  protected readonly store = inject(DiningOrdersStore);
  private readonly transloco = inject(TranslocoService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly columns: readonly Column[] = ['new', 'preparing', 'ready'];
  protected readonly stations: readonly StationFilter[] = ['All', 'Kitchen', 'Bar'];
  protected readonly station = signal<StationFilter>('All');
  protected readonly sound = signal(false);
  private readonly clock = inject(HotelClock);
  private readonly now = signal(this.clock.now());
  private readonly seen = new Set<string>();
  private audio: AudioContext | null = null;

  protected readonly cards = computed<Record<Column, TicketCard[]>>(() => {
    const result: Record<Column, TicketCard[]> = { new: [], preparing: [], ready: [] };
    for (const order of this.store.orders()) {
      if (!['Placed', 'Accepted', 'Preparing', 'Ready'].includes(order.status)) {
        continue;
      }
      for (const ticket of order.tickets) {
        if (this.station() !== 'All' && ticket.station !== this.station()) {
          continue;
        }
        const column: Column | null =
          ticket.status === 'New'
            ? 'new'
            : ticket.status === 'Preparing'
              ? 'preparing'
              : ticket.status === 'Ready'
                ? 'ready'
                : null;
        if (column) {
          result[column].push({ order, ticket });
        }
      }
    }
    return result;
  });

  constructor() {
    const timer = setInterval(() => this.now.set(this.clock.now()), TICK_MS);
    inject(DestroyRef).onDestroy(() => {
      clearInterval(timer);
      void this.audio?.close();
    });
    // Sound on a new order: only for orders that arrive while the display is open (the first load is silent), once each.
    effect(() => {
      const placed = this.store.placed();
      const fresh = placed.filter((order) => !this.seen.has(order.id));
      fresh.forEach((order) => this.seen.add(order.id));
      if (fresh.length > 0 && this.seen.size > fresh.length && this.sound()) {
        this.chime();
      }
    });
  }

  protected linesOf(card: TicketCard) {
    return card.order.lines.filter((line) => line.station === card.ticket.station);
  }

  protected age(order: OrderResponse): number {
    return minutesSince(order.placedAt, this.now());
  }

  protected acceptLeft(order: OrderResponse): number {
    return Math.max(0, Math.ceil((Date.parse(order.acceptBy) - this.now()) / 60_000));
  }

  protected busy(card: TicketCard): boolean {
    return this.store.busyId() === card.order.id || this.store.busyId() === card.ticket.id;
  }

  /** Browsers allow sound only after a tap: switching it on is that tap. */
  protected toggleSound(): void {
    this.sound.set(!this.sound());
    if (this.sound()) {
      this.audio ??= new AudioContext();
      void this.audio.resume();
      this.chime();
    }
  }

  protected async act(action: OrderAction, order: OrderResponse): Promise<void> {
    try {
      await this.store.act(action, order.id);
    } catch (error) {
      this.fail(error);
    }
  }

  protected async ticket(action: TicketAction, card: TicketCard): Promise<void> {
    try {
      await this.store.ticket(action, card.ticket.id);
    } catch (error) {
      this.fail(error);
    }
  }

  private fail(error: unknown): void {
    const code = problemCode(error);
    const key =
      code === 'dining.invalid_order_transition' || code === 'dining.order_changed'
        ? `dining.errors.${code}`
        : 'dining.errors.general';
    this.snackBar.open(this.transloco.translate(key), undefined, { duration: 5000 });
  }

  private chime(): void {
    const audio = this.audio;
    if (!audio) {
      return;
    }
    const oscillator = audio.createOscillator();
    const gain = audio.createGain();
    oscillator.frequency.value = 880;
    gain.gain.setValueAtTime(0.2, audio.currentTime);
    gain.gain.exponentialRampToValueAtTime(0.001, audio.currentTime + 0.6);
    oscillator.connect(gain).connect(audio.destination);
    oscillator.start();
    oscillator.stop(audio.currentTime + 0.6);
  }
}
