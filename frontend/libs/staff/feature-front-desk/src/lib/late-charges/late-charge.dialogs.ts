import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Api, LateChargeResponse, PaymentMethod, settleLateCharge, writeOffLateCharge } from '@hos/shared/api-client';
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
  MatError,
  MatFormField,
  MatInput,
  MatLabel,
  MatOption,
  MatSelect,
} from '@hos/shared/ui';
import { PAYMENT_METHODS } from '../dialogs/check-out.dialog';
import { actionErrorKey } from '../shared/action-error';
import { FrontDeskFormat } from '../shared/front-desk-format';

const IMPORTS = [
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
  MatInput,
  MatError,
  MatSelect,
  MatOption,
];

/** Base of the two dialogs: one idempotency key per dialog, busy and error state. */
abstract class LateChargeDialog {
  protected readonly api = inject(Api);
  protected readonly ref = inject<MatDialogRef<unknown, LateChargeResponse>>(MatDialogRef);
  protected readonly format = inject(FrontDeskFormat);
  protected readonly charge = inject<LateChargeResponse>(MAT_DIALOG_DATA);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly key = crypto.randomUUID();

  protected async run(action: () => Promise<LateChargeResponse>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      this.ref.close(await action());
    } catch (error) {
      this.error.set(actionErrorKey(error));
    } finally {
      this.busy.set(false);
    }
  }
}

/** B7: the guest paid the late charge (or was refunded the credit) — recorded with method and reference. */
@Component({
  selector: 'hos-settle-late-charge-dialog',
  imports: IMPORTS,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 mat-dialog-title>
      {{
        (charge.kind === 'Credit' ? 'frontDesk.lateCharges.refundTitle' : 'frontDesk.lateCharges.settleTitle')
          | transloco
      }}
    </h2>
    <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
      <mat-dialog-content class="flex flex-col gap-3">
        <p class="m-0 text-hos-sm">
          {{ charge.description }} · <span class="data-text">{{ format.money(charge.amount) }}</span>
        </p>
        <mat-form-field>
          <mat-label>{{ 'frontDesk.payment.method' | transloco }}</mat-label>
          <mat-select formControlName="method">
            @for (method of methods; track method) {
              <mat-option [value]="method">{{ 'frontDesk.payment.methods.' + method | transloco }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field>
          <mat-label>{{ 'frontDesk.payment.reference' | transloco }}</mat-label>
          <input matInput formControlName="reference" maxlength="100" />
        </mat-form-field>
        @if (error()) {
          <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
            <hos-icon name="error" size="sm" variant="critical" />{{ error()! | transloco }}
          </p>
        }
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button type="button" mat-dialog-close>{{ 'common.cancel' | transloco }}</button>
        <button mat-flat-button type="submit" [disabled]="busy()">
          {{ 'frontDesk.lateCharges.settleConfirm' | transloco }}
        </button>
      </mat-dialog-actions>
    </form>
  `,
})
export class SettleLateChargeDialog extends LateChargeDialog {
  protected readonly methods = PAYMENT_METHODS;
  protected readonly form = inject(NonNullableFormBuilder).group({
    method: ['Card' as PaymentMethod],
    reference: [''],
  });

  protected submit(): Promise<void> {
    const value = this.form.getRawValue();
    return this.run(() =>
      this.api.invoke(
        settleLateCharge,
        { id: this.charge.id, body: { method: value.method, reference: value.reference.trim() || null } },
        idempotent(this.key),
      ),
    );
  }
}

/** B7 + B6: the hotel gives the late charge up, with a reason; above the reversal limit a manager must do it. */
@Component({
  selector: 'hos-write-off-late-charge-dialog',
  imports: IMPORTS,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 mat-dialog-title>{{ 'frontDesk.lateCharges.writeOffTitle' | transloco }}</h2>
    <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
      <mat-dialog-content class="flex flex-col gap-3">
        <p class="m-0 text-hos-sm">
          {{ charge.description }} · <span class="data-text">{{ format.money(charge.amount) }}</span>
        </p>
        <mat-form-field>
          <mat-label>{{ 'frontDesk.reverse.reason' | transloco }}</mat-label>
          <input matInput formControlName="reason" required maxlength="200" />
          @if (form.controls.reason.hasError('required')) {
            <mat-error>{{ 'frontDesk.validation.required' | transloco }}</mat-error>
          }
        </mat-form-field>
        @if (error()) {
          <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
            <hos-icon name="error" size="sm" variant="critical" />{{ error()! | transloco }}
          </p>
        }
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button type="button" mat-dialog-close>{{ 'common.cancel' | transloco }}</button>
        <button mat-flat-button type="submit" [disabled]="busy()">
          {{ 'frontDesk.lateCharges.writeOffConfirm' | transloco }}
        </button>
      </mat-dialog-actions>
    </form>
  `,
})
export class WriteOffLateChargeDialog extends LateChargeDialog {
  protected readonly form = inject(NonNullableFormBuilder).group({ reason: ['', Validators.required] });

  protected submit(): Promise<void> {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return Promise.resolve();
    }
    return this.run(() =>
      this.api.invoke(
        writeOffLateCharge,
        { id: this.charge.id, body: { reason: this.form.controls.reason.value.trim() } },
        idempotent(this.key),
      ),
    );
  }
}
