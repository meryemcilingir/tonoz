import { ChangeDetectionStrategy, Component, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, ConsentView, getMyConsents, setMyConsent } from '@hos/shared/api-client';
import { TranslocoPipe } from '@hos/shared/i18n';

/**
 * Privacy (task 3.7): the guest gives or withdraws their consents. Nothing is given until the guest (or reception, on
 * the guest's word) says so; the latest decision counts. Without "AI assistance" the guest's texts are never sent to an
 * AI provider.
 */
@Component({
  selector: 'hos-guest-privacy',
  imports: [TranslocoPipe, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <a routerLink="/" class="self-start text-hos-sm text-hos-text-secondary">
      <span aria-hidden="true" class="inline-block rtl:rotate-180">‹</span> {{ 'hotel.back' | transloco }}
    </a>
    <h1 class="m-0 font-hos-brand text-hos-2xl font-semibold">{{ 'privacy.title' | transloco }}</h1>
    <p class="m-0 text-hos-base text-hos-text-secondary">{{ 'privacy.intro' | transloco }}</p>
    @if (consents(); as list) {
      <ul class="m-0 flex list-none flex-col gap-3 p-0">
        @for (consent of list; track consent.type) {
          <li class="rounded-hos-lg border border-hos-border bg-hos-surface p-4">
            <label class="flex min-h-hos-touch cursor-pointer items-start gap-3">
              <input
                #box
                type="checkbox"
                class="mt-1 size-5"
                [checked]="consent.granted"
                [disabled]="busy()"
                (change)="set(consent.type, box.checked)"
                [attr.data-consent]="consent.type"
              />
              <span class="flex flex-col gap-1">
                <span class="font-medium">{{ 'privacy.types.' + consent.type + '.title' | transloco }}</span>
                <span class="text-hos-sm text-hos-text-secondary">{{
                  'privacy.types.' + consent.type + '.text' | transloco
                }}</span>
              </span>
            </label>
          </li>
        }
      </ul>
    } @else if (failed()) {
      <p class="m-0 text-hos-base" role="alert">{{ 'privacy.unavailable' | transloco }}</p>
    } @else {
      <div
        class="h-40 animate-pulse rounded-hos-lg bg-hos-skeleton motion-reduce:animate-none"
        role="status"
        [attr.aria-label]="'common.loading' | transloco"
      ></div>
    }
    @if (saved()) {
      <p class="m-0 text-hos-sm" role="status">{{ 'privacy.saved' | transloco }}</p>
    }
  `,
})
export class PrivacyPage implements OnInit {
  private readonly api = inject(Api);
  protected readonly consents = signal<ConsentView[] | null>(null);
  protected readonly failed = signal(false);
  protected readonly busy = signal(false);
  protected readonly saved = signal(false);

  async ngOnInit(): Promise<void> {
    try {
      this.consents.set(await this.api.invoke(getMyConsents));
    } catch {
      this.failed.set(true);
    }
  }

  protected async set(type: string, granted: boolean): Promise<void> {
    this.busy.set(true);
    this.saved.set(false);
    try {
      this.consents.set(await this.api.invoke(setMyConsent, { body: { type, granted } }));
      this.saved.set(true);
    } catch {
      this.failed.set(true);
      this.consents.set(null);
    } finally {
      this.busy.set(false);
    }
  }
}
