import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, resource, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { adjustStock, Api, createStockItem, listStockItems, StockItemResponse } from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import { RealtimeConnection } from '@hos/shared/realtime';
import {
  EmptyStateComponent,
  IconComponent,
  LoadErrorComponent,
  MatButton,
  MatFormField,
  MatInput,
  MatLabel,
  MatProgressBar,
  MatSnackBar,
} from '@hos/shared/ui';
import { ORDERS_CHANGED } from './dining.store';

/**
 * Stock (task 3.12; D2, ADR-0027): what the kitchen has of each stocked dish. Orders reserve a portion when they are
 * placed and give it back when they end early; here the F&B team counts in deliveries and writes off what spoiled, and
 * adds new stock items. Low stock (at or below the alert level) is marked with an icon and words, not only colour.
 */
@Component({
  selector: 'hos-stock-page',
  imports: [
    FormsModule,
    TranslocoPipe,
    IconComponent,
    EmptyStateComponent,
    LoadErrorComponent,
    MatButton,
    MatFormField,
    MatLabel,
    MatInput,
    MatProgressBar,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-5xl flex-col gap-6 p-4 md:p-6">
      <header>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'dining.stock.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'dining.stock.subtitle' | transloco }}</p>
      </header>

      @if (stock.error() && !stock.hasValue()) {
        <hos-load-error [message]="'dining.loadFailed' | transloco" (retry)="stock.reload()" />
      } @else if (!stock.hasValue()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else if (sorted().length === 0) {
        <hos-empty-state icon="inventory_2" [title]="'dining.stock.empty' | transloco" />
      } @else {
        <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="stock-items">
          @for (item of sorted(); track item.id) {
            <li
              class="flex flex-wrap items-center gap-3 rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3"
              [attr.data-stock]="item.name"
              [attr.data-low]="low(item)"
            >
              <span class="min-w-0 flex-1">
                <span class="block font-medium">{{ item.name }}</span>
                <span class="block text-hos-xs text-hos-text-secondary">
                  {{ 'dining.stock.alertAt' | transloco: { threshold: item.lowThreshold, unit: item.unit } }}
                </span>
              </span>
              @if (low(item)) {
                <span class="status-inline text-hos-sm text-hos-warning">
                  <hos-icon name="warning" size="sm" variant="status" />{{ 'dining.stock.low' | transloco }}
                </span>
              }
              <span class="data-text text-hos-lg font-semibold">
                {{ 'dining.stock.onHand' | transloco: { count: item.quantityOnHand, unit: item.unit } }}
              </span>
              <form class="flex items-start gap-2" (ngSubmit)="adjust(item)">
                <mat-form-field class="w-28" subscriptSizing="dynamic">
                  <mat-label>{{ 'dining.stock.change' | transloco }}</mat-label>
                  <input
                    matInput
                    type="number"
                    step="1"
                    [name]="'delta-' + item.id"
                    [ngModel]="deltas()[item.id] ?? null"
                    (ngModelChange)="setDelta(item, $event)"
                  />
                </mat-form-field>
                <button mat-stroked-button type="submit" class="mt-2" [disabled]="busy() || !deltas()[item.id]">
                  {{ 'dining.stock.apply' | transloco }}
                </button>
              </form>
            </li>
          }
        </ul>
        <p class="m-0 text-hos-xs text-hos-text-secondary">{{ 'dining.stock.changeHint' | transloco }}</p>
      }

      <section class="flex flex-col gap-3 border-t border-hos-divider pt-4" aria-labelledby="new-stock">
        <h2 id="new-stock" class="m-0 text-hos-lg font-semibold">{{ 'dining.stock.newItem' | transloco }}</h2>
        <form class="flex flex-wrap items-start gap-3" (ngSubmit)="add()">
          <mat-form-field class="w-56">
            <mat-label>{{ 'dining.stock.name' | transloco }}</mat-label>
            <input matInput name="name" required maxlength="80" [(ngModel)]="name" />
          </mat-form-field>
          <mat-form-field class="w-32">
            <mat-label>{{ 'dining.stock.unit' | transloco }}</mat-label>
            <input matInput name="unit" required maxlength="20" [(ngModel)]="unit" />
          </mat-form-field>
          <mat-form-field class="w-32">
            <mat-label>{{ 'dining.stock.quantity' | transloco }}</mat-label>
            <input matInput name="quantity" type="number" min="0" required [(ngModel)]="quantity" />
          </mat-form-field>
          <mat-form-field class="w-36">
            <mat-label>{{ 'dining.stock.threshold' | transloco }}</mat-label>
            <input matInput name="threshold" type="number" min="0" required [(ngModel)]="threshold" />
          </mat-form-field>
          <button mat-flat-button type="submit" class="mt-2" [disabled]="busy() || !canAdd()">
            {{ 'dining.stock.add' | transloco }}
          </button>
        </form>
      </section>
    </div>
  `,
})
export class StockPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);

  protected readonly busy = signal(false);
  protected readonly deltas = signal<Readonly<Record<string, number>>>({});
  protected readonly name = signal('');
  protected readonly unit = signal('portion');
  protected readonly quantity = signal(10);
  protected readonly threshold = signal(2);

  protected readonly stock = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(listStockItems),
  });
  protected readonly sorted = computed(() =>
    [...(this.stock.value() ?? [])].sort((a, b) => a.name.localeCompare(b.name)),
  );
  protected readonly canAdd = computed(
    () => !!this.name().trim() && !!this.unit().trim() && this.quantity() >= 0 && this.threshold() >= 0,
  );

  constructor() {
    // Orders reserve and return portions: the counts follow them live.
    const realtime = inject(RealtimeConnection);
    const offs = [
      realtime.onMessage(ORDERS_CHANGED, () => this.stock.reload()),
      realtime.onReconnected(() => this.stock.reload()),
    ];
    inject(DestroyRef).onDestroy(() => offs.forEach((off) => off()));
  }

  protected low(item: StockItemResponse): boolean {
    return item.quantityOnHand <= item.lowThreshold;
  }

  protected setDelta(item: StockItemResponse, value: number | null): void {
    this.deltas.update((deltas) => ({ ...deltas, [item.id]: Number.isInteger(value) ? (value as number) : 0 }));
  }

  protected adjust(item: StockItemResponse): Promise<void> {
    const delta = this.deltas()[item.id] ?? 0;
    return this.run(async () => {
      await this.api.invoke(adjustStock, { id: item.id, body: { delta } });
      this.deltas.update(({ [item.id]: _done, ...rest }) => rest);
    }, 'dining.stock.adjusted');
  }

  protected add(): Promise<void> {
    return this.run(async () => {
      await this.api.invoke(createStockItem, {
        body: {
          name: this.name().trim(),
          unit: this.unit().trim(),
          quantity: this.quantity(),
          lowThreshold: this.threshold(),
        },
      });
      this.name.set('');
    }, 'dining.stock.added');
  }

  private async run(action: () => Promise<unknown>, done: string): Promise<void> {
    this.busy.set(true);
    try {
      await action();
      this.stock.reload();
      this.snackBar.open(this.transloco.translate(done), undefined, { duration: 3000 });
    } catch {
      this.snackBar.open(this.transloco.translate('dining.stock.failed'), undefined, { duration: 5000 });
    } finally {
      this.busy.set(false);
    }
  }
}
