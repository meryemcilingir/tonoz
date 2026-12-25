import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  inject,
  Injector,
  resource,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Api,
  cancelDeliveredDiningOrder,
  LateChargeResponse,
  listDiningLosses,
  listDiningOrders,
  listLateCharges,
  MoneyDto,
  OrderResponse,
} from '@hos/shared/api-client';
import { AuthStore, idempotent } from '@hos/shared/auth';
import { LanguageService, TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import { RealtimeConnection } from '@hos/shared/realtime';
import {
  EmptyStateComponent,
  IconComponent,
  LoadErrorComponent,
  MAT_DIALOG_DATA,
  MatButton,
  MatDialog,
  MatDialogActions,
  MatDialogClose,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
  MatFormField,
  MatInput,
  MatLabel,
  MatProgressBar,
  MatSnackBar,
} from '@hos/shared/ui';
import { formatMoney, problemCode } from '@hos/shared/util';
import { firstValueFrom } from 'rxjs';
import { ORDERS_CHANGED } from './dining.store';

/** Permission to cancel a delivered order (task 3.5; GM, FBM). */
export const ORDERS_CANCEL_DELIVERED = 'orders.cancel-delivered';

/** Realtime hint of Billing to the property group (`BillingMessageTypes.LateChargesChanged`). */
const LATE_CHARGES_CHANGED = 'billing.late-charges-changed';

/** Asks why a delivered order is cancelled; the reason goes on the guest's bill next to the correction. */
@Component({
  selector: 'hos-cancel-delivered-dialog',
  imports: [
    FormsModule,
    TranslocoPipe,
    IconComponent,
    MatButton,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatDialogClose,
    MatFormField,
    MatLabel,
    MatInput,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 mat-dialog-title>{{ 'dining.report.cancelTitle' | transloco: { room: order.roomNumber ?? '' } }}</h2>
    <form (ngSubmit)="submit()">
      <mat-dialog-content class="flex flex-col gap-3">
        <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'dining.report.cancelHint' | transloco }}</p>
        <mat-form-field>
          <mat-label>{{ 'dining.report.reason' | transloco }}</mat-label>
          <input matInput name="reason" required maxlength="200" [(ngModel)]="reason" />
        </mat-form-field>
        @if (error()) {
          <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
            <hos-icon name="error" size="sm" variant="critical" />{{ error()! | transloco }}
          </p>
        }
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button type="button" mat-dialog-close>{{ 'common.cancel' | transloco }}</button>
        <button mat-flat-button type="submit" [disabled]="busy() || !reason().trim()">
          {{ 'dining.report.cancelConfirm' | transloco }}
        </button>
      </mat-dialog-actions>
    </form>
  `,
})
export class CancelDeliveredDialog {
  private readonly api = inject(Api);
  private readonly ref = inject<MatDialogRef<unknown, OrderResponse>>(MatDialogRef);
  protected readonly order = inject<OrderResponse>(MAT_DIALOG_DATA);
  protected readonly reason = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  private readonly key = crypto.randomUUID();

  protected async submit(): Promise<void> {
    if (!this.reason().trim()) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    try {
      this.ref.close(
        await this.api.invoke(
          cancelDeliveredDiningOrder,
          { id: this.order.id, body: { reason: this.reason().trim() } },
          idempotent(this.key),
        ),
      );
    } catch (error) {
      this.error.set(
        problemCode(error) === 'dining.invalid_order_transition'
          ? 'dining.errors.dining.invalid_order_transition'
          : 'dining.errors.general',
      );
    } finally {
      this.busy.set(false);
    }
  }
}

/**
 * The F&B report (task 3.5): what room service did not turn into revenue — food prepared for guests who had left and
 * delivered orders cancelled after a complaint (unbilled losses), and room-service charges that reached a stay after
 * check-out (late charges, followed up by the front desk). Recent deliveries can be cancelled here; Billing reverses the
 * room charge. Live.
 */
@Component({
  selector: 'hos-fb-report-page',
  imports: [TranslocoPipe, IconComponent, EmptyStateComponent, LoadErrorComponent, MatButton, MatProgressBar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-5xl flex-col gap-6 p-4 md:p-6">
      <header>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'dining.report.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'dining.report.subtitle' | transloco }}</p>
      </header>

      <section class="flex flex-col gap-2" aria-labelledby="fb-late">
        <h2 id="fb-late" class="m-0 text-hos-lg font-semibold">{{ 'dining.report.lateCharges' | transloco }}</h2>
        <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'dining.report.lateChargesHint' | transloco }}</p>
        @if (lateCharges.error() && !lateCharges.hasValue()) {
          <hos-load-error [message]="'dining.loadFailed' | transloco" (retry)="lateCharges.reload()" />
        } @else if (!lateCharges.hasValue()) {
          <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
        } @else if (lateCharges.value().length === 0) {
          <p class="m-0 text-hos-sm">{{ 'dining.report.noLateCharges' | transloco }}</p>
        } @else {
          <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="fb-late-charges">
            @for (charge of lateCharges.value(); track charge.id) {
              <li
                class="flex flex-wrap items-center gap-3 rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3"
                [attr.data-status]="charge.status"
              >
                <span class="data-text font-semibold">{{ charge.roomNumber }}</span>
                <span class="min-w-0 flex-1">{{ charge.description }}</span>
                <span class="status-inline text-hos-sm">
                  <hos-icon
                    [name]="charge.status === 'Open' ? 'schedule' : 'check_circle'"
                    size="sm"
                    variant="status"
                  />
                  {{ 'frontDesk.lateCharges.statuses.' + charge.status | transloco }}
                </span>
                <span class="data-text font-semibold">{{ signedLate(charge) }}</span>
              </li>
            }
          </ul>
        }
      </section>

      <section class="flex flex-col gap-2" aria-labelledby="fb-losses">
        <h2 id="fb-losses" class="m-0 text-hos-lg font-semibold">{{ 'dining.report.losses' | transloco }}</h2>
        @if (losses.error() && !losses.hasValue()) {
          <hos-load-error [message]="'dining.loadFailed' | transloco" (retry)="losses.reload()" />
        } @else if (!losses.hasValue()) {
          <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
        } @else if (losses.value().length === 0) {
          <p class="m-0 text-hos-sm">{{ 'dining.report.noLosses' | transloco }}</p>
        } @else {
          <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="fb-losses">
            @for (order of losses.value(); track order.id) {
              <li
                class="flex flex-wrap items-center gap-3 rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3"
              >
                <span class="data-text font-semibold">{{ order.roomNumber }}</span>
                <span class="min-w-0 flex-1">{{ items(order) }}</span>
                <span class="text-hos-sm text-hos-text-secondary">{{
                  'dining.report.reasons.' + (order.endReason ?? 'GuestDeparted') | transloco
                }}</span>
                <span class="data-text font-semibold">{{ money(order.total) }}</span>
              </li>
            }
          </ul>
        }
      </section>

      <section class="flex flex-col gap-2" aria-labelledby="fb-delivered">
        <h2 id="fb-delivered" class="m-0 text-hos-lg font-semibold">{{ 'dining.report.delivered' | transloco }}</h2>
        @if (orders.error() && !orders.hasValue()) {
          <hos-load-error [message]="'dining.loadFailed' | transloco" (retry)="orders.reload()" />
        } @else if (!orders.hasValue()) {
          <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
        } @else if (delivered().length === 0) {
          <hos-empty-state icon="restaurant" [title]="'dining.report.noDelivered' | transloco" />
        } @else {
          <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="fb-delivered">
            @for (order of delivered(); track order.id) {
              <li
                class="flex flex-wrap items-center gap-3 rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3"
                [attr.data-order-room]="order.roomNumber"
              >
                <span class="data-text font-semibold">{{ order.roomNumber }}</span>
                <span class="min-w-0 flex-1">{{ items(order) }}</span>
                <span class="data-text font-semibold">{{ money(order.total) }}</span>
                @if (canCancel()) {
                  <button mat-stroked-button type="button" (click)="cancel(order)" data-action="cancel-delivered">
                    {{ 'dining.report.cancel' | transloco }}
                  </button>
                }
              </li>
            }
          </ul>
        }
      </section>
    </div>
  `,
})
export class FbReportPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly language = inject(LanguageService);
  private readonly dialog = inject(MatDialog);
  private readonly injector = inject(Injector);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);

  protected readonly lateCharges = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(listLateCharges, { open: false }),
  });
  protected readonly losses = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(listDiningLosses),
  });
  protected readonly orders = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(listDiningOrders, { open: false }),
  });
  protected readonly delivered = computed(() =>
    (this.orders.value() ?? [])
      .filter((order) => order.status === 'Delivered')
      .sort((a, b) => (b.deliveredAt ?? '').localeCompare(a.deliveredAt ?? '')),
  );
  protected readonly canCancel = computed(() => this.auth.permissionSet().has(ORDERS_CANCEL_DELIVERED));

  constructor() {
    const realtime = inject(RealtimeConnection);
    const reloadOrders = () => {
      this.orders.reload();
      this.losses.reload();
    };
    const offs = [
      realtime.onMessage(ORDERS_CHANGED, reloadOrders),
      realtime.onMessage(LATE_CHARGES_CHANGED, () => this.lateCharges.reload()),
      realtime.onReconnected(() => {
        reloadOrders();
        this.lateCharges.reload();
      }),
    ];
    inject(DestroyRef).onDestroy(() => offs.forEach((off) => off()));
  }

  protected money(value: MoneyDto): string {
    return formatMoney(value.amount, value.currency, this.language.current());
  }

  /** A credit (owed back to the guest) shows as a negative amount. */
  protected signedLate(charge: LateChargeResponse): string {
    return `${charge.kind === 'Credit' ? '−' : ''}${this.money(charge.amount)}`;
  }

  protected items(order: OrderResponse): string {
    return order.lines.map((line) => `${line.quantity} × ${line.name}`).join(', ');
  }

  protected async cancel(order: OrderResponse): Promise<void> {
    const ref = this.dialog.open(CancelDeliveredDialog, {
      data: order,
      width: '28rem',
      maxWidth: 'calc(100vw - 2rem)',
      autoFocus: 'first-tabbable',
      injector: this.injector,
    });
    if (await firstValueFrom(ref.afterClosed())) {
      this.snackBar.open(this.transloco.translate('dining.report.cancelled'), undefined, { duration: 4000 });
      this.orders.reload();
      this.losses.reload();
    }
  }
}
