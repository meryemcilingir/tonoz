import { ChangeDetectionStrategy, Component, computed, effect, inject, resource, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Api, searchAvailability, StayResponse, walkInGuest } from '@hos/shared/api-client';
import { idempotent } from '@hos/shared/auth';
import { TranslocoPipe } from '@hos/shared/i18n';
import {
  IconComponent,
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
  MatRadioButton,
  MatRadioGroup,
  MatSelect,
} from '@hos/shared/ui';
import { addDays, FrontDeskStore } from '@hos/staff/data-access-front-desk';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { actionErrorKey } from '../shared/action-error';
import { FrontDeskFormat } from '../shared/front-desk-format';

/** A finished walk-in: the new stay and the guest's name for the QR dialog that follows. */
export interface WalkInResult {
  readonly stay: StayResponse;
  readonly guest: string;
}

/**
 * Walk-in (F3): a guest without a reservation takes a ready room now. The room's type decides the offers (availability
 * search for tonight until the departure); the reservation and the stay are created together (ADR-0016).
 */
@Component({
  selector: 'hos-walk-in-dialog',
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
    MatError,
    MatSelect,
    MatOption,
    MatRadioGroup,
    MatRadioButton,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 mat-dialog-title>{{ 'frontDesk.walkIn.title' | transloco }}</h2>
    <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
      <mat-dialog-content class="flex flex-col gap-3">
        @if (frontDesk.readyRooms().length === 0) {
          <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'frontDesk.walkIn.noRooms' | transloco }}</p>
        } @else {
          <div class="grid gap-3 sm:grid-cols-3">
            <mat-form-field class="sm:col-span-1">
              <mat-label>{{ 'frontDesk.room' | transloco }}</mat-label>
              <mat-select formControlName="roomId" required>
                @for (room of frontDesk.readyRooms(); track room.roomId) {
                  <mat-option [value]="room.roomId">{{ room.number }} · {{ room.roomTypeCode }}</mat-option>
                }
              </mat-select>
            </mat-form-field>
            <mat-form-field>
              <mat-label>{{ 'frontDesk.departure' | transloco }}</mat-label>
              <input matInput type="date" formControlName="departure" [min]="tomorrow()" required />
            </mat-form-field>
            <mat-form-field>
              <mat-label>{{ 'frontDesk.adults' | transloco }}</mat-label>
              <input matInput type="number" min="1" max="6" formControlName="adults" required />
            </mat-form-field>
          </div>

          @if (offers.isLoading()) {
            <p class="m-0 text-hos-sm text-hos-text-muted" role="status">
              {{ 'frontDesk.walkIn.loadingRates' | transloco }}
            </p>
          } @else if (offerList().length) {
            <mat-radio-group
              formControlName="ratePlanId"
              class="flex flex-col gap-1"
              [attr.aria-label]="'frontDesk.ratePlan' | transloco"
            >
              @for (offer of offerList(); track offer.ratePlanId) {
                <mat-radio-button [value]="offer.ratePlanId">
                  <span class="font-medium">{{ offer.name }}</span>
                  <span class="data-text ms-2">{{ format.money(offer.total) }}</span>
                </mat-radio-button>
              }
            </mat-radio-group>
          } @else if (form.controls.roomId.value) {
            <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'frontDesk.walkIn.noRates' | transloco }}</p>
          }

          <div class="grid gap-3 sm:grid-cols-2">
            <mat-form-field>
              <mat-label>{{ 'frontDesk.guestForm.firstName' | transloco }}</mat-label>
              <input matInput formControlName="firstName" autocomplete="off" required />
              @if (form.controls.firstName.hasError('required')) {
                <mat-error>{{ 'frontDesk.validation.required' | transloco }}</mat-error>
              }
            </mat-form-field>
            <mat-form-field>
              <mat-label>{{ 'frontDesk.guestForm.lastName' | transloco }}</mat-label>
              <input matInput formControlName="lastName" autocomplete="off" required />
              @if (form.controls.lastName.hasError('required')) {
                <mat-error>{{ 'frontDesk.validation.required' | transloco }}</mat-error>
              }
            </mat-form-field>
          </div>
        }
        @if (error()) {
          <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
            <hos-icon name="error" size="sm" variant="critical" />{{ error()! | transloco }}
          </p>
        }
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button type="button" mat-dialog-close>{{ 'common.cancel' | transloco }}</button>
        <button mat-flat-button type="submit" [disabled]="busy() || frontDesk.readyRooms().length === 0">
          {{ 'frontDesk.walkIn.confirm' | transloco }}
        </button>
      </mat-dialog-actions>
    </form>
  `,
})
export class WalkInDialog {
  private readonly ref = inject<MatDialogRef<WalkInDialog, WalkInResult>>(MatDialogRef);
  private readonly api = inject(Api);
  protected readonly frontDesk = inject(FrontDeskStore);
  private readonly businessDay = inject(BusinessDayStore);
  protected readonly format = inject(FrontDeskFormat);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  private readonly key = crypto.randomUUID();

  protected readonly today = computed(() => this.businessDay.date() ?? '');
  protected readonly tomorrow = computed(() => (this.today() ? addDays(this.today(), 1) : ''));

  protected readonly form = inject(NonNullableFormBuilder).group({
    roomId: ['', Validators.required],
    departure: [this.tomorrow(), Validators.required],
    adults: [1, [Validators.required, Validators.min(1)]],
    ratePlanId: ['', Validators.required],
    firstName: ['', Validators.required],
    lastName: ['', Validators.required],
  });
  private readonly values = toSignal(this.form.valueChanges, { initialValue: this.form.getRawValue() });

  private readonly room = computed(() =>
    this.frontDesk.readyRooms().find((room) => room.roomId === this.values().roomId),
  );

  protected readonly offers = resource({
    params: () => {
      const room = this.room();
      const departure = this.values().departure;
      return room && departure && departure > this.today()
        ? { arrival: this.today(), departure, adults: this.values().adults ?? 1 }
        : undefined;
    },
    loader: ({ params }) =>
      this.api.invoke(searchAvailability, {
        arrival: params.arrival,
        departure: params.departure,
        adults: params.adults,
      }),
  });

  protected readonly offerList = computed(() => {
    const type = this.room()?.roomTypeId;
    return this.offers.hasValue()
      ? (this.offers.value().roomTypes.find((candidate) => candidate.roomTypeId === type)?.ratePlans ?? [])
      : [];
  });

  constructor() {
    // The first offer is preselected (BAR comes first); another room type brings other offers.
    effect(() => {
      const offers = this.offerList();
      const current = this.form.controls.ratePlanId.value;
      if (!offers.some((offer) => offer.ratePlanId === current)) {
        this.form.controls.ratePlanId.setValue(offers[0]?.ratePlanId ?? '');
      }
    });
  }

  protected async submit(): Promise<void> {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const value = this.form.getRawValue();
    this.busy.set(true);
    this.error.set(null);
    try {
      const stay = await this.api.invoke(
        walkInGuest,
        {
          body: {
            roomId: value.roomId,
            departure: value.departure,
            ratePlanId: value.ratePlanId,
            adults: value.adults,
            children: 0,
            booker: {
              firstName: value.firstName.trim(),
              lastName: value.lastName.trim(),
              email: null,
              phone: null,
              language: 'en',
              vipLevel: 0,
            },
            overrideReason: null,
          },
        },
        idempotent(this.key),
      );
      this.ref.close({ stay, guest: `${value.firstName.trim()} ${value.lastName.trim()}` });
    } catch (error) {
      this.error.set(actionErrorKey(error));
    } finally {
      this.busy.set(false);
    }
  }
}
