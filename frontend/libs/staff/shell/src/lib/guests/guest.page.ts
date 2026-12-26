import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, resource, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import {
  addGuestPreference,
  Api,
  ConsentView,
  eraseGuest,
  getGuest,
  getReservationGuest,
  PreferenceView,
  recordGuestConsent,
  removeGuestPreference,
} from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
  IconComponent,
  LoadErrorComponent,
  MatButton,
  MatFormField,
  MatInput,
  MatLabel,
  MatOption,
  MatSelect,
  MatSnackBar,
} from '@hos/shared/ui';

/** The 14 EU allergens (Regulation (EU) No 1169/2011) as the server codes them (ADR-0027 §3). */
const EU_ALLERGEN_CODES = [
  'Gluten',
  'Crustaceans',
  'Eggs',
  'Fish',
  'Peanuts',
  'Soybeans',
  'Milk',
  'Nuts',
  'Celery',
  'Mustard',
  'Sesame',
  'Sulphites',
  'Lupin',
  'Molluscs',
] as const;

/** Category and tag as one choice in the form; allergies are always tagged Food or Room (owner, 2026-12-24). */
const KINDS = [
  { key: 'Pillow', category: 'Pillow' },
  { key: 'RoomLocation', category: 'RoomLocation' },
  { key: 'RoomAllergy', category: 'Allergy', allergyTag: 'Room' },
  { key: 'FoodAllergy', category: 'Allergy', allergyTag: 'Food' },
  { key: 'Dietary', category: 'Dietary' },
  { key: 'HousekeepingNote', category: 'Note', department: 'Housekeeping' },
  { key: 'FoodAndBeverageNote', category: 'Note', department: 'FoodAndBeverage' },
  { key: 'FrontOfficeNote', category: 'Note', department: 'FrontOffice' },
] as const;

/**
 * A guest (task 3.7). The server sends only what the caller's department may see (matrix note 7): housekeeping and F&B
 * get the name, language and their preferences; the front office also contact data, consents and the stay history and
 * may change preferences and consents (`reservations.modify`); owners and general managers may erase (`guests.erase`).
 */
@Component({
  selector: 'hos-guest-page',
  imports: [
    ReactiveFormsModule,
    DatePipe,
    TranslocoPipe,
    IconComponent,
    LoadErrorComponent,
    MatButton,
    MatFormField,
    MatLabel,
    MatInput,
    MatSelect,
    MatOption,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-4xl flex-col gap-6 p-4 md:p-6">
      @if (guest.error()) {
        <hos-load-error [message]="'guests.loadFailed' | transloco" (retry)="guest.reload()" />
      } @else if (guest.hasValue()) {
        @let view = guest.value();
        <header>
          <h1 class="m-0 text-hos-2xl font-semibold" data-testid="guest-name">
            {{ view.firstName }} {{ view.lastName }}
          </h1>
          <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">
            {{ 'guests.language' | transloco }}: {{ view.language }}
            @if (view.vipLevel > 0) {
              · VIP {{ view.vipLevel }}
            }
          </p>
          @if (view.erased) {
            <p class="warning-status mt-2 mb-0 flex items-center gap-2 px-3 py-2 text-hos-sm" role="status">
              <hos-icon name="warning" size="sm" variant="status" />{{ 'guests.erased' | transloco }}
            </p>
          }
          @if (view.possibleDuplicateOf) {
            <p class="warning-status mt-2 mb-0 flex items-center gap-2 px-3 py-2 text-hos-sm" role="status">
              <hos-icon name="warning" size="sm" variant="status" />{{ 'guests.possibleDuplicateHint' | transloco }}
            </p>
          }
        </header>

        @if (view.email || view.phone) {
          <section aria-labelledby="contact-heading">
            <h2 id="contact-heading" class="mt-0 mb-2 text-hos-lg font-semibold">{{ 'guests.contact' | transloco }}</h2>
            <p class="m-0 text-hos-sm break-all">{{ view.email }}</p>
            <p class="m-0 text-hos-sm">{{ view.phone }}</p>
          </section>
        }

        <section aria-labelledby="preferences-heading">
          <h2 id="preferences-heading" class="mt-0 mb-2 text-hos-lg font-semibold">
            {{ 'guests.preferences' | transloco }}
          </h2>
          @if (view.preferences.length === 0) {
            <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'guests.noPreferences' | transloco }}</p>
          } @else {
            <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="guest-preferences">
              @for (preference of view.preferences; track preference.id) {
                <li class="flex items-center justify-between gap-3 rounded-hos-md border border-hos-border px-3 py-2">
                  <span>
                    <span class="text-hos-xs text-hos-text-secondary">{{
                      'guests.kinds.' + kindOf(preference) | transloco
                    }}</span>
                    <span class="block">{{ preference.value }}</span>
                    @if (preference.allergen && preference.allergen !== 'Other') {
                      <span class="block text-hos-xs text-hos-text-secondary" data-testid="preference-allergen">{{
                        'dining.allergen.' + preference.allergen | transloco
                      }}</span>
                    }
                  </span>
                  @if (canEdit() && !view.erased) {
                    <button mat-button type="button" (click)="remove(preference)" [disabled]="busy()">
                      {{ 'guests.remove' | transloco }}
                    </button>
                  }
                </li>
              }
            </ul>
          }
          @if (canEdit() && !view.erased) {
            <form
              class="mt-3 grid gap-3 md:grid-cols-[1fr_1fr_2fr_auto] md:items-start"
              [formGroup]="form"
              (ngSubmit)="add()"
              novalidate
            >
              <mat-form-field>
                <mat-label>{{ 'guests.kind' | transloco }}</mat-label>
                <mat-select formControlName="kind" required>
                  @for (kind of kinds; track kind.key) {
                    <mat-option [value]="kind.key">{{ 'guests.kinds.' + kind.key | transloco }}</mat-option>
                  }
                </mat-select>
              </mat-form-field>
              @if (form.controls.kind.value === 'FoodAllergy') {
                <!-- Task 3.4 (ADR-0027 §3): the EU allergen lets the menu warn the guest; anything else is Other + its text. -->
                <mat-form-field>
                  <mat-label>{{ 'guests.allergen' | transloco }}</mat-label>
                  <mat-select formControlName="allergen" data-testid="preference-allergen-select">
                    @for (code of allergens; track code) {
                      <mat-option [value]="code">{{ 'dining.allergen.' + code | transloco }}</mat-option>
                    }
                  </mat-select>
                </mat-form-field>
              } @else {
                <span class="hidden md:block"></span>
              }
              <mat-form-field>
                <mat-label>{{ 'guests.value' | transloco }}</mat-label>
                <input matInput formControlName="value" maxlength="200" required />
              </mat-form-field>
              <button mat-flat-button type="submit" class="md:mt-2" [disabled]="busy()">
                {{ 'guests.add' | transloco }}
              </button>
            </form>
          }
        </section>

        @if (view.consents) {
          <section aria-labelledby="consents-heading">
            <h2 id="consents-heading" class="mt-0 mb-2 text-hos-lg font-semibold">
              {{ 'guests.consents' | transloco }}
            </h2>
            <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="guest-consents">
              @for (consent of view.consents; track consent.type) {
                <li
                  class="flex flex-wrap items-center justify-between gap-3 rounded-hos-md border border-hos-border px-3 py-2"
                  [attr.data-consent]="consent.type"
                >
                  <span>
                    <span class="block font-medium">{{ 'guests.consentTypes.' + consent.type | transloco }}</span>
                    <span class="block text-hos-sm" data-testid="consent-state">
                      {{ (consent.granted ? 'guests.given' : 'guests.notGiven') | transloco }}
                    </span>
                    <span class="block text-hos-xs text-hos-text-secondary">{{ sourceOf(consent) }}</span>
                  </span>
                  @if (canEdit() && !view.erased) {
                    <button
                      mat-button
                      type="button"
                      (click)="setConsent(consent, !consent.granted)"
                      [disabled]="busy()"
                    >
                      {{ (consent.granted ? 'guests.withdraw' : 'guests.give') | transloco }}
                    </button>
                  }
                </li>
              }
            </ul>
            @if (view.consentHistory && view.consentHistory.length > 0) {
              <details class="mt-2" data-testid="consent-history">
                <summary class="cursor-pointer text-hos-sm">{{ 'guests.consentHistory' | transloco }}</summary>
                <ol class="m-0 mt-2 flex list-none flex-col gap-1 p-0 text-hos-sm">
                  @for (decision of view.consentHistory; track $index) {
                    <li>
                      {{ 'guests.consentTypes.' + decision.type | transloco }} ·
                      {{ (decision.granted ? 'guests.given' : 'guests.withdrawn') | transloco }}
                      <span class="block text-hos-xs text-hos-text-secondary">{{ sourceOf(decision) }}</span>
                    </li>
                  }
                </ol>
              </details>
            }
          </section>
        }

        @if (view.history && view.history.length > 0) {
          <section aria-labelledby="history-heading">
            <h2 id="history-heading" class="mt-0 mb-2 text-hos-lg font-semibold">{{ 'guests.history' | transloco }}</h2>
            <ul class="m-0 flex list-none flex-col gap-1 p-0 text-hos-sm">
              @for (entry of view.history; track $index) {
                <li>
                  {{ 'guests.historyKinds.' + entry.kind | transloco }}
                  @if (entry.date) {
                    · {{ entry.date | date: 'mediumDate' : 'UTC' : language() }}
                  }
                </li>
              }
            </ul>
          </section>
        }

        @if (canErase() && !view.erased) {
          <section class="border-t border-hos-divider pt-4">
            <p class="mt-0 mb-2 text-hos-xs text-hos-text-secondary">{{ 'guests.eraseHint' | transloco }}</p>
            @if (confirmingErase()) {
              <div class="flex flex-wrap gap-2" role="group" [attr.aria-label]="'guests.eraseAction' | transloco">
                <button mat-flat-button type="button" (click)="erase()" [disabled]="busy()">
                  {{ 'guests.eraseConfirm' | transloco }}
                </button>
                <button mat-button type="button" (click)="confirmingErase.set(false)">
                  {{ 'guests.cancel' | transloco }}
                </button>
              </div>
            } @else {
              <button mat-button type="button" (click)="confirmingErase.set(true)">
                {{ 'guests.eraseAction' | transloco }}
              </button>
            }
          </section>
        }
      } @else {
        <div
          class="h-32 animate-pulse rounded-hos-md bg-hos-skeleton motion-reduce:animate-none"
          role="status"
          [attr.aria-label]="'common.loading' | transloco"
        ></div>
      }
    </div>
  `,
})
export class GuestPage {
  /** Route parameters: a guest id, or the reservation whose booker to show. */
  readonly id = input<string>();
  readonly reservationId = input<string>();

  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);

  protected readonly kinds = KINDS;
  protected readonly allergens = [...EU_ALLERGEN_CODES, 'Other'] as const;
  protected readonly busy = signal(false);
  protected readonly confirmingErase = signal(false);
  protected readonly language = computed(() => this.transloco.getActiveLang());
  protected readonly canEdit = computed(() => this.auth.permissionSet().has('reservations.modify'));
  protected readonly canErase = computed(() => this.auth.permissionSet().has('guests.erase'));
  protected readonly guest = resource({
    params: () => ({ id: this.id(), reservationId: this.reservationId() }),
    loader: ({ params }) =>
      params.reservationId
        ? this.api.invoke(getReservationGuest, { reservationId: params.reservationId })
        : this.api.invoke(getGuest, { id: params.id ?? '' }),
  });
  protected readonly form = inject(NonNullableFormBuilder).group({
    kind: ['', Validators.required],
    value: ['', [Validators.required, Validators.maxLength(200)]],
    allergen: ['Other'],
  });

  protected kindOf(preference: PreferenceView): string {
    return (
      KINDS.find(
        (kind) =>
          kind.category === preference.category &&
          (!('allergyTag' in kind) || kind.allergyTag === preference.allergyTag) &&
          (!('department' in kind) || kind.department === preference.department),
      )?.key ?? preference.category
    );
  }

  protected sourceOf(consent: Pick<ConsentView, 'source' | 'recordedAt'>): string {
    if (!consent.source || !consent.recordedAt) {
      return this.transloco.translate('guests.neverDecided');
    }

    const when = new Intl.DateTimeFormat(this.language(), { dateStyle: 'medium', timeStyle: 'short' }).format(
      new Date(consent.recordedAt),
    );
    return this.transloco.translate(consent.source === 'Guest' ? 'guests.byGuest' : 'guests.byStaff', { when });
  }

  protected async add(): Promise<void> {
    const view = this.guest.value();
    const kind = KINDS.find((candidate) => candidate.key === this.form.controls.kind.value);
    if (this.form.invalid || !view || !kind) {
      this.form.markAllAsTouched();
      return;
    }

    await this.run(async () => {
      await this.api.invoke(addGuestPreference, {
        id: view.id,
        body: {
          category: kind.category,
          allergyTag: 'allergyTag' in kind ? kind.allergyTag : null,
          department: 'department' in kind ? kind.department : null,
          value: this.form.controls.value.value,
          allergen: kind.key === 'FoodAllergy' ? this.form.controls.allergen.value : null,
        },
      });
      this.form.reset({ kind: '', value: '', allergen: 'Other' });
    });
  }

  protected remove(preference: PreferenceView): Promise<void> {
    const view = this.guest.value();
    return view
      ? this.run(() => this.api.invoke(removeGuestPreference, { id: view.id, preferenceId: preference.id }))
      : Promise.resolve();
  }

  protected setConsent(consent: ConsentView, granted: boolean): Promise<void> {
    const view = this.guest.value();
    return view
      ? this.run(() => this.api.invoke(recordGuestConsent, { id: view.id, body: { type: consent.type, granted } }))
      : Promise.resolve();
  }

  protected async erase(): Promise<void> {
    const view = this.guest.value();
    if (!view) {
      return;
    }

    await this.run(() => this.api.invoke(eraseGuest, { id: view.id }));
    await this.router.navigateByUrl('/guests');
  }

  private async run(action: () => Promise<unknown>): Promise<void> {
    this.busy.set(true);
    try {
      await action();
    } catch {
      this.snackBar.open(this.transloco.translate('guests.failed'), undefined, { duration: 4000 });
    } finally {
      this.busy.set(false);
      this.guest.reload();
    }
  }
}
