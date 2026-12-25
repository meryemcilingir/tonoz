import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CreateWorkOrder, WorkOrderCategory, WorkOrderPriority } from '@hos/shared/api-client';
import { TranslocoPipe } from '@hos/shared/i18n';
import {
  MatButton,
  MatDialogActions,
  MatDialogClose,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
  MatFormField,
  MatInput,
  MatLabel,
  MatOption,
  MatSelect,
} from '@hos/shared/ui';
import { RoomBoardStore, sortRooms } from '@hos/staff/data-access-operations';

/** What the dialog closes with: the work order to report and, optionally, a photo of the problem (task 3.10). */
export interface WorkOrderReport {
  readonly body: CreateWorkOrder;
  readonly photo: File | null;
}

/** The photo types the server accepts (it checks the bytes itself; this only narrows the picker). */
export const PHOTO_TYPES = 'image/jpeg,image/png,image/webp';

/** Uploads above this are refused by the server; the dialog says so before sending. */
export const MAX_PHOTO_BYTES = 10 * 1024 * 1024;

/**
 * Reports a problem in a room (task 2.4), with an optional photo from the camera (task 3.10). Closes with the report; the
 * page sends it with its Idempotency-Key and then uploads the photo.
 */
@Component({
  selector: 'hos-report-work-order-dialog',
  imports: [
    FormsModule,
    TranslocoPipe,
    MatButton,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatDialogClose,
    MatFormField,
    MatLabel,
    MatInput,
    MatSelect,
    MatOption,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 mat-dialog-title>{{ 'maintenance.report.title' | transloco }}</h2>
    <mat-dialog-content class="flex flex-col gap-2">
      <mat-form-field class="w-full">
        <mat-label>{{ 'maintenance.report.room' | transloco }}</mat-label>
        <mat-select [ngModel]="roomId()" (ngModelChange)="roomId.set($event)" required>
          @for (room of rooms(); track room.roomId) {
            <mat-option [value]="room.roomId">{{ room.number }}</mat-option>
          }
        </mat-select>
      </mat-form-field>
      <mat-form-field class="w-full">
        <mat-label>{{ 'maintenance.report.category' | transloco }}</mat-label>
        <mat-select [ngModel]="category()" (ngModelChange)="category.set($event)">
          @for (value of categories; track value) {
            <mat-option [value]="value">{{ 'maintenance.category.' + value | transloco }}</mat-option>
          }
        </mat-select>
      </mat-form-field>
      <mat-form-field class="w-full">
        <mat-label>{{ 'maintenance.report.priority' | transloco }}</mat-label>
        <mat-select [ngModel]="priority()" (ngModelChange)="priority.set($event)">
          @for (value of priorities; track value) {
            <mat-option [value]="value">{{ 'maintenance.priority.' + value | transloco }}</mat-option>
          }
        </mat-select>
      </mat-form-field>
      <mat-form-field class="w-full">
        <mat-label>{{ 'maintenance.report.description' | transloco }}</mat-label>
        <textarea
          matInput
          rows="3"
          maxlength="1000"
          required
          [ngModel]="description()"
          (ngModelChange)="description.set($event)"
        ></textarea>
      </mat-form-field>
      <label class="flex flex-col gap-1 text-hos-sm" for="work-order-photo">
        <span class="font-medium">{{ 'maintenance.photos.add' | transloco }}</span>
        <input
          id="work-order-photo"
          type="file"
          capture="environment"
          [accept]="photoTypes"
          (change)="pick($event)"
          data-testid="work-order-photo-input"
        />
        @if (photoTooLarge()) {
          <span class="critical-status px-2 py-1" role="alert">{{ 'maintenance.photos.tooLarge' | transloco }}</span>
        } @else {
          <span class="text-hos-text-muted">{{ 'maintenance.photos.hint' | transloco }}</span>
        }
      </label>
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button type="button" mat-dialog-close>{{ 'common.back' | transloco }}</button>
      <button mat-flat-button type="button" [disabled]="!valid()" (click)="submit()">
        {{ 'maintenance.report.submit' | transloco }}
      </button>
    </mat-dialog-actions>
  `,
})
export class ReportWorkOrderDialog {
  private readonly board = inject(RoomBoardStore);
  private readonly ref = inject<MatDialogRef<ReportWorkOrderDialog, WorkOrderReport>>(MatDialogRef);
  protected readonly photoTypes = PHOTO_TYPES;
  protected readonly photo = signal<File | null>(null);
  protected readonly photoTooLarge = computed(() => (this.photo()?.size ?? 0) > MAX_PHOTO_BYTES);
  protected readonly rooms = computed(() => sortRooms(this.board.list()));
  protected readonly categories: readonly WorkOrderCategory[] = [
    'Hvac',
    'Plumbing',
    'Electrical',
    'Furniture',
    'Other',
  ];
  protected readonly priorities: readonly WorkOrderPriority[] = ['Urgent', 'High', 'Normal', 'Low'];
  protected readonly roomId = signal<string | null>(null);
  protected readonly category = signal<WorkOrderCategory>('Other');
  protected readonly priority = signal<WorkOrderPriority>('Normal');
  protected readonly description = signal('');
  protected readonly valid = computed(
    () => this.roomId() !== null && this.description().trim().length > 0 && !this.photoTooLarge(),
  );

  protected pick(event: Event): void {
    this.photo.set((event.target as HTMLInputElement).files?.[0] ?? null);
  }

  protected submit(): void {
    this.ref.close({
      body: {
        roomId: this.roomId(),
        location: null,
        category: this.category(),
        priority: this.priority(),
        description: this.description().trim(),
      },
      photo: this.photo(),
    });
  }
}
