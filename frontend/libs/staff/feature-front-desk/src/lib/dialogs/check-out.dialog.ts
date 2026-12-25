import { ChangeDetectionStrategy, Component, computed, inject, resource, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import {
  Api,
  checkOutGuest,
  findFolioByStay,
  listDiningOrders,
  PaymentMethod,
  recordPayment,
} from '@hos/shared/api-client';
import { idempotent } from '@hos/shared/auth';
import { TranslocoPipe } from '@hos/shared/i18n';
import {
  IconComponent,
  MAT_DIALOG_DATA,
  MatButton,
  MatDialogActions,
  MatDialogClose,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
  MatFormField,
  MatLabel,
  MatOption,
  MatSelect,
} from '@hos/shared/ui';
import { folioSummary } from '@hos/staff/data-access-operations';
import { actionErrorKey } from '../shared/action-error';
import { FrontDeskFormat } from '../shared/front-desk-format';

export interface CheckOutDialogData {
  readonly stayId: string;
  readonly guest: string;
  readonly roomNumber: string | null;
}

export const PAYMENT_METHODS: readonly PaymentMethod[] = ['Card', 'Cash', 'BankTransfer', 'Other'];

/**
 * Check-out (F6): the folio is reviewed, an open balance is paid (card by default), then the stay closes — atomically
 * with the folio (ADR-0016). A balance that is not zero cannot be closed; the payment comes first.
 */
@Component({
  selector: 'hos-check-out-dialog',
  imports: [
    ReactiveFormsModule,
    TranslocoPipe,
    IconComponent,
    MatButton,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatDialogClose,
    MatFormField,
    MatLabel,
    MatSelect,
    MatOption,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 mat-dialog-title>{{ 'frontDesk.checkOut.title' | transloco }}</h2>
    <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
      <mat-dialog-content class="flex flex-col gap-3">
        <p class="m-0 text-hos-sm">
          <span class="font-medium">{{ data.guest }}</span>
          <span class="text-hos-text-secondary">
            · {{ 'frontDesk.roomNumber' | transloco: { number: data.roomNumber } }}</span
          >
        </p>
        @if (openOrders() > 0) {
          <p
            class="status-inline m-0 rounded-hos-md bg-hos-warning-bg p-3 text-hos-sm text-hos-warning"
            role="alert"
            data-testid="check-out-open-orders"
          >
            <hos-icon name="room_service" size="sm" variant="status" />{{
              'dining.checkOut.openOrders' | transloco: { count: openOrders() }
            }}
          </p>
        }
        @if (folio.isLoading()) {
          <p class="m-0 text-hos-sm text-hos-text-muted" role="status">{{ 'frontDesk.folio.loading' | transloco }}</p>
        } @else if (summary(); as summary) {
          <dl class="m-0 grid grid-cols-[1fr_auto] gap-x-6 gap-y-1 text-hos-sm">
            <dt class="text-hos-text-muted">{{ 'frontDesk.folio.charges' | transloco }}</dt>
            <dd class="data-text m-0 text-end">{{ format.money(summary.charges) }}</dd>
            <dt class="text-hos-text-muted">{{ 'frontDesk.folio.payments' | transloco }}</dt>
            <dd class="data-text m-0 text-end">{{ format.money(summary.payments) }}</dd>
            <dt class="font-medium">{{ 'frontDesk.folio.balance' | transloco }}</dt>
            <dd class="data-text m-0 text-end font-semibold" data-testid="check-out-balance">
              {{ format.money(summary.balance) }}
            </dd>
          </dl>
          @if (owes()) {
            <mat-form-field>
              <mat-label>{{ 'frontDesk.payment.method' | transloco }}</mat-label>
              <mat-select formControlName="method">
                @for (method of methods; track method) {
                  <mat-option [value]="method">{{ 'frontDesk.payment.methods.' + method | transloco }}</mat-option>
                }
              </mat-select>
            </mat-form-field>
          }
        } @else if (folio.error()) {
          <p class="critical-status m-0 px-3 py-2 text-hos-sm" role="alert">
            {{ 'frontDesk.folio.loadFailed' | transloco }}
          </p>
        }
        @if (error()) {
          <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
            <hos-icon name="error" size="sm" variant="critical" />{{ error()! | transloco }}
          </p>
        }
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button type="button" mat-dialog-close>{{ 'common.cancel' | transloco }}</button>
        <button mat-flat-button type="submit" [disabled]="busy() || !summary()">
          {{ (owes() ? 'frontDesk.checkOut.payAndCheckOut' : 'frontDesk.checkOut.confirm') | transloco }}
        </button>
      </mat-dialog-actions>
    </form>
  `,
})
export class CheckOutDialog {
  protected readonly data = inject<CheckOutDialogData>(MAT_DIALOG_DATA);
  private readonly ref = inject<MatDialogRef<CheckOutDialog, boolean>>(MatDialogRef);
  private readonly api = inject(Api);
  protected readonly format = inject(FrontDeskFormat);
  protected readonly methods = PAYMENT_METHODS;
  protected readonly form = inject(NonNullableFormBuilder).group({ method: ['Card' as PaymentMethod] });
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  private readonly paymentKey = crypto.randomUUID();
  private readonly checkOutKey = crypto.randomUUID();

  protected readonly folio = resource({
    params: () => this.data.stayId,
    loader: ({ params }) => this.api.invoke(findFolioByStay, { stayId: params }),
  });
  /**
   * Open room-service orders of the stay (task 3.4, ADR-0027 §5): check-out is not blocked, but reception sees them first
   * so they can ask the guest to wait. Without orders.view, or if Dining does not answer, nothing is shown.
   */
  private readonly orders = resource({
    params: () => this.data.stayId,
    loader: ({ params }) => this.api.invoke(listDiningOrders, { stayId: params, open: true }).catch(() => []),
  });
  protected readonly openOrders = computed(() => (this.orders.hasValue() ? this.orders.value().length : 0));
  protected readonly summary = computed(() => (this.folio.hasValue() ? folioSummary(this.folio.value()) : null));
  protected readonly owes = computed(() => Number(this.summary()?.balance.amount ?? '0') > 0);

  protected async submit(): Promise<void> {
    const folio = this.folio.hasValue() ? this.folio.value() : null;
    if (!folio) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      if (this.owes()) {
        await this.api.invoke(
          recordPayment,
          { id: folio.id, body: { amount: folio.balance, method: this.form.controls.method.value, reference: null } },
          idempotent(this.paymentKey),
        );
      }
      await this.api.invoke(checkOutGuest, { id: this.data.stayId }, idempotent(this.checkOutKey));
      this.ref.close(true);
    } catch (error) {
      this.error.set(actionErrorKey(error));
      this.folio.reload();
    } finally {
      this.busy.set(false);
    }
  }
}
