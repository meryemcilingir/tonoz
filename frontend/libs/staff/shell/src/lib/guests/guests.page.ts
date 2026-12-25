import { ChangeDetectionStrategy, Component, inject, resource, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, searchGuests } from '@hos/shared/api-client';
import { TranslocoPipe } from '@hos/shared/i18n';
import { IconComponent, LoadErrorComponent, MatFormField, MatInput, MatLabel } from '@hos/shared/ui';

/**
 * Guests (task 3.7): find a guest by last name (front office also by e-mail). What a guest page shows depends on the
 * caller's department (matrix note 7); the server decides it.
 */
@Component({
  selector: 'hos-guests-page',
  imports: [
    FormsModule,
    RouterLink,
    TranslocoPipe,
    IconComponent,
    LoadErrorComponent,
    MatFormField,
    MatInput,
    MatLabel,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-4xl flex-col gap-4 p-4 md:p-6">
      <header>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'guests.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'guests.subtitle' | transloco }}</p>
      </header>
      <mat-form-field class="max-w-md">
        <mat-label>{{ 'guests.search' | transloco }}</mat-label>
        <input matInput type="search" [ngModel]="search()" (ngModelChange)="search.set($event)" autocomplete="off" />
      </mat-form-field>
      @if (guests.error()) {
        <hos-load-error [message]="'guests.loadFailed' | transloco" (retry)="guests.reload()" />
      } @else if (guests.hasValue() && guests.value().length === 0) {
        <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'guests.empty' | transloco }}</p>
      } @else if (guests.hasValue()) {
        <ul class="m-0 flex list-none flex-col divide-y divide-hos-divider p-0" data-testid="guest-list">
          @for (guest of guests.value(); track guest.id) {
            <li>
              <a class="flex items-center gap-3 py-3 no-underline" [routerLink]="['/guests', guest.id]">
                <span class="font-medium">{{ guest.firstName }} {{ guest.lastName }}</span>
                @if (guest.vipLevel > 0) {
                  <span class="text-hos-xs text-hos-text-secondary">VIP {{ guest.vipLevel }}</span>
                }
                @if (guest.possibleDuplicate) {
                  <span class="warning-status flex items-center gap-1 px-2 py-0.5 text-hos-xs">
                    <hos-icon name="warning" size="sm" variant="status" />{{ 'guests.possibleDuplicate' | transloco }}
                  </span>
                }
              </a>
            </li>
          }
        </ul>
      } @else {
        <div
          class="h-24 animate-pulse rounded-hos-md bg-hos-skeleton motion-reduce:animate-none"
          role="status"
          [attr.aria-label]="'common.loading' | transloco"
        ></div>
      }
    </div>
  `,
})
export class GuestsPage {
  private readonly api = inject(Api);
  protected readonly search = signal('');
  protected readonly guests = resource({
    params: () => this.search().trim(),
    loader: ({ params }) => this.api.invoke(searchGuests, params ? { search: params } : {}),
  });
}
