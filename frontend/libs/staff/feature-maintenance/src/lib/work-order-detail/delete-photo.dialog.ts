import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Api, deleteWorkOrderPhoto } from '@hos/shared/api-client';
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
  MatHint,
  MatInput,
  MatLabel,
} from '@hos/shared/ui';
import { maintenanceErrorKey } from '../shared/maintenance-errors';

export interface DeletePhotoData {
  readonly workOrderId: string;
  readonly photoId: string;
  readonly photoUrl: string;
  readonly number: number;
}

/**
 * Owner, 2026-12-26: a manager deletes a work order photo with a reason (e.g. it shows a guest or their belongings). The
 * photo is gone for good; the reason is kept in the audit log. Closes with `true` once deleted.
 */
@Component({
  selector: 'hos-delete-photo-dialog',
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
    MatInput,
    MatHint,
    MatError,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 mat-dialog-title>{{ 'maintenance.photos.deleteTitle' | transloco }}</h2>
    <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
      <mat-dialog-content class="flex flex-col gap-3">
        <img
          class="aspect-[4/3] w-40 rounded-hos-sm border border-hos-border object-cover"
          [src]="data.photoUrl"
          [alt]="'maintenance.photos.alt' | transloco: { number: data.number }"
        />
        <p class="m-0 text-hos-sm">{{ 'maintenance.photos.deleteExplanation' | transloco }}</p>
        <mat-form-field>
          <mat-label>{{ 'maintenance.photos.deleteReason' | transloco }}</mat-label>
          <input matInput formControlName="reason" required maxlength="200" data-testid="delete-photo-reason" />
          <mat-hint>{{ 'maintenance.photos.deleteReasonHint' | transloco }}</mat-hint>
          @if (form.controls.reason.hasError('required')) {
            <mat-error>{{ 'maintenance.photos.deleteReasonRequired' | transloco }}</mat-error>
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
        <button mat-flat-button type="submit" [disabled]="busy()" data-testid="delete-photo-confirm">
          {{ 'maintenance.photos.deleteConfirm' | transloco }}
        </button>
      </mat-dialog-actions>
    </form>
  `,
})
export class DeletePhotoDialog {
  private readonly api = inject(Api);
  private readonly ref = inject<MatDialogRef<DeletePhotoDialog, boolean>>(MatDialogRef);
  protected readonly data = inject<DeletePhotoData>(MAT_DIALOG_DATA);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly form = inject(NonNullableFormBuilder).group({ reason: ['', Validators.required] });

  protected async submit(): Promise<void> {
    const reason = this.form.controls.reason.value.trim();
    if (this.form.invalid || reason.length === 0) {
      this.form.controls.reason.setErrors({ required: true });
      this.form.markAllAsTouched();
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    try {
      await this.api.invoke(deleteWorkOrderPhoto, {
        id: this.data.workOrderId,
        photoId: this.data.photoId,
        body: { reason },
      });
      this.ref.close(true);
    } catch (error) {
      this.error.set(maintenanceErrorKey(error));
    } finally {
      this.busy.set(false);
    }
  }
}
