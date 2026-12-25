import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { GuestRequestsStore } from '@hos/guest/data-access';
import { RoomPrivacyState } from '@hos/shared/api-client';
import { TranslocoPipe } from '@hos/shared/i18n';

/**
 * The room's privacy (task 3.3): Do Not Disturb, Make Up Room, or neither. Housekeeping sees it at once; DND postpones
 * the day's cleaning until it is switched off.
 */
@Component({
  selector: 'hos-guest-room-privacy',
  imports: [TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section
      class="flex flex-col gap-3 rounded-hos-lg border border-hos-border bg-hos-surface p-5"
      aria-labelledby="room-privacy-heading"
    >
      <h2 class="m-0 text-hos-lg font-semibold" id="room-privacy-heading">{{ 'roomPrivacy.title' | transloco }}</h2>
      <div class="flex flex-col gap-2" role="radiogroup" aria-labelledby="room-privacy-heading">
        @for (option of options; track option) {
          <label
            class="flex min-h-hos-touch cursor-pointer items-start gap-3 rounded-hos-md border border-hos-border px-4 py-3"
            [class.border-hos-tenant-accent]="store.privacy() === option"
          >
            <input
              type="radio"
              name="room-privacy"
              class="mt-1 size-5"
              [value]="option"
              [checked]="store.privacy() === option"
              [disabled]="busy() || store.privacy() === null"
              (change)="set(option)"
              [attr.data-privacy]="option"
            />
            <span class="flex flex-col gap-1">
              <span class="font-medium">{{ 'roomPrivacy.states.' + option + '.title' | transloco }}</span>
              <span class="text-hos-sm text-hos-text-secondary">{{
                'roomPrivacy.states.' + option + '.text' | transloco
              }}</span>
            </span>
          </label>
        }
      </div>
      @if (failed()) {
        <p class="m-0 text-hos-sm" role="alert">{{ 'roomPrivacy.failed' | transloco }}</p>
      }
    </section>
  `,
})
export class RoomPrivacyCard {
  protected readonly store = inject(GuestRequestsStore);
  protected readonly options: readonly RoomPrivacyState[] = ['None', 'DoNotDisturb', 'MakeUpRoom'];
  protected readonly busy = signal(false);
  protected readonly failed = signal(false);

  protected async set(state: RoomPrivacyState): Promise<void> {
    this.busy.set(true);
    this.failed.set(!(await this.store.setPrivacy(state)));
    this.busy.set(false);
  }
}
