import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { GuestStayStore } from '@hos/guest/data-access';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';
import { PRODUCT_NAME } from '@hos/shared/util';
import { ArabicFont } from './arabic-font';
import { GUEST_LANGUAGES, LANGUAGE_NAMES } from './guest-languages';

/**
 * The guest app's frame: the hotel's name (the product name until the stay is known), the language switch — every
 * language in its own name, applied at once without a reload (`<html lang dir>` follows) — and an offline notice.
 */
@Component({
  selector: 'hos-guest-layout',
  imports: [RouterOutlet, TranslocoPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="flex min-h-dvh flex-col bg-hos-bg text-hos-text-primary">
      <header class="flex items-center gap-3 border-b border-hos-border bg-hos-surface px-4 py-3">
        <p class="m-0 flex-1 truncate font-hos-brand text-hos-lg font-semibold" data-testid="guest-hotel">
          {{ stay.hotelName() ?? productName }}
        </p>
        <label class="flex items-center gap-2 text-hos-sm">
          <span class="sr-only">{{ 'language.label' | transloco }}</span>
          <select
            class="min-h-hos-touch rounded-hos-md border border-hos-border bg-hos-surface px-2 text-hos-sm text-hos-text-primary"
            [value]="language.current()"
            (change)="choose($event)"
            data-testid="guest-language"
          >
            @for (code of languages; track code) {
              <option [value]="code" [attr.lang]="code">{{ names[code] }}</option>
            }
          </select>
        </label>
      </header>
      @if (offline()) {
        <p class="warning-status m-0 px-4 py-2 text-hos-sm" role="status">{{ 'offline' | transloco }}</p>
      }
      <main class="mx-auto flex w-full max-w-xl flex-1 flex-col gap-4 px-4 py-6">
        <router-outlet />
      </main>
    </div>
  `,
})
export class GuestLayout {
  protected readonly language = inject(LanguageService);
  protected readonly stay = inject(GuestStayStore);
  protected readonly productName = PRODUCT_NAME;
  protected readonly languages = GUEST_LANGUAGES;
  protected readonly names = LANGUAGE_NAMES;
  protected readonly offline = signal(typeof navigator !== 'undefined' && navigator.onLine === false);

  constructor() {
    inject(ArabicFont);
    const update = () => this.offline.set(!navigator.onLine);
    window.addEventListener('online', update);
    window.addEventListener('offline', update);
    inject(DestroyRef).onDestroy(() => {
      window.removeEventListener('online', update);
      window.removeEventListener('offline', update);
    });
  }

  protected choose(event: Event): void {
    void this.language.use((event.target as HTMLSelectElement).value);
  }
}
