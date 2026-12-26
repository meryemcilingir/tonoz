import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { ServiceRequestResponse } from '@hos/shared/api-client';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';
import { IconComponent } from '@hos/shared/ui';

/**
 * A request's text for staff (task 3.6, ADR-0030): the translation into the hotel's language when there is one, with a
 * toggle to the guest's own words; the original alone while the translation is pending, when the guest has not
 * allowed AI processing, or when no translation could be made. Machine translations say so (simulated ones too).
 */
@Component({
  selector: 'hos-request-text',
  imports: [TranslocoPipe, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'flex flex-col gap-1' },
  template: `
    @if (translated() && !showOriginal()) {
      <p class="m-0 text-hos-sm" data-testid="request-translation" [attr.lang]="request().translation?.language">
        {{ request().translation?.text }}
      </p>
    } @else {
      <p class="m-0 text-hos-sm" data-testid="request-original" [attr.lang]="request().language" dir="auto">
        {{ request().description }}
      </p>
    }
    @if (translated()) {
      <p class="m-0 flex flex-wrap items-center gap-2 text-hos-xs text-hos-text-secondary">
        <hos-icon name="translate" size="xs" />
        <span>{{
          (showOriginal()
            ? 'guestRequests.translation.original'
            : simulated()
              ? 'guestRequests.translation.simulated'
              : 'guestRequests.translation.machine'
          ) | transloco: { language: sourceLanguage() }
        }}</span>
        <button
          type="button"
          class="min-h-(--touch-target-min) text-hos-xs font-medium text-hos-primary underline"
          [attr.aria-pressed]="showOriginal()"
          (click)="showOriginal.set(!showOriginal())"
          data-testid="request-text-toggle"
        >
          {{
            (showOriginal() ? 'guestRequests.translation.showTranslation' : 'guestRequests.translation.showOriginal')
              | transloco
          }}
        </button>
      </p>
    } @else if (status() === 'NotAllowed') {
      <p class="m-0 text-hos-xs text-hos-text-secondary" data-testid="request-translation-not-allowed">
        {{ 'guestRequests.translation.notAllowed' | transloco: { language: sourceLanguage() } }}
      </p>
    } @else if (status() === 'Unavailable') {
      <p class="m-0 text-hos-xs text-hos-text-secondary" data-testid="request-translation-unavailable">
        {{ 'guestRequests.translation.unavailable' | transloco: { language: sourceLanguage() } }}
      </p>
    }
  `,
})
export class RequestTextComponent {
  readonly request = input.required<ServiceRequestResponse>();
  private readonly languages = inject(LanguageService);
  protected readonly showOriginal = signal(false);
  protected readonly status = computed(() => this.request().translation?.status ?? null);
  protected readonly translated = computed(() => this.status() === 'Translated' && !!this.request().translation?.text);
  protected readonly simulated = computed(() => this.request().translation?.simulated === true);

  /** "German", "Almanca": the guest's language named in the screen's language. */
  protected readonly sourceLanguage = computed(() => {
    const code = this.request().language;
    if (!code) {
      return '';
    }
    try {
      return new Intl.DisplayNames([this.languages.current()], { type: 'language' }).of(code) ?? code;
    } catch {
      return code;
    }
  });
}
