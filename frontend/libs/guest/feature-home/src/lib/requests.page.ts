import { ChangeDetectionStrategy, Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  formatHotelInstant,
  GUEST_REQUEST_CATEGORIES,
  GuestRequestCategory,
  GuestRequestsStore,
  GuestStayStore,
  needsDescription,
  SendOutcome,
} from '@hos/guest/data-access';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';

const DESCRIPTION_MAX = 500;

/**
 * Requests (task 3.3): quick requests and a free text in the guest's own language, and where each one stands — live,
 * through the guest hub. A stay may send a few requests in a short time; beyond that the guest is asked to wait or call
 * reception, in their language.
 */
@Component({
  selector: 'hos-guest-requests',
  imports: [TranslocoPipe, RouterLink, FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <a routerLink="/" class="self-start text-hos-sm text-hos-text-secondary">
      <span aria-hidden="true" class="inline-block rtl:rotate-180">‹</span> {{ 'hotel.back' | transloco }}
    </a>
    <h1 class="m-0 font-hos-brand text-hos-2xl font-semibold">{{ 'requests.title' | transloco }}</h1>
    <p class="m-0 text-hos-base text-hos-text-secondary">{{ 'requests.intro' | transloco }}</p>

    <form class="flex flex-col gap-3 rounded-hos-lg border border-hos-border bg-hos-surface p-5" (ngSubmit)="send()">
      <fieldset class="m-0 flex flex-col gap-2 border-0 p-0">
        <legend class="mb-2 text-hos-base font-semibold">{{ 'requests.what' | transloco }}</legend>
        <div class="grid grid-cols-1 gap-2 sm:grid-cols-2">
          @for (category of categories; track category) {
            <label
              class="flex min-h-hos-touch cursor-pointer items-center gap-3 rounded-hos-md border border-hos-border px-4 py-2"
              [class.border-hos-tenant-accent]="selected() === category"
            >
              <input
                type="radio"
                name="category"
                class="size-5"
                [value]="category"
                [checked]="selected() === category"
                (change)="choose(category)"
                [attr.data-category]="category"
              />
              <span>{{ 'requests.categories.' + category | transloco }}</span>
            </label>
          }
        </div>
      </fieldset>
      @if (selected(); as category) {
        <label class="flex flex-col gap-1" for="request-text">
          <span class="text-hos-sm font-medium">
            {{ (required() ? 'requests.describe' : 'requests.details') | transloco }}
          </span>
          <textarea
            id="request-text"
            name="description"
            rows="3"
            class="rounded-hos-md border border-hos-border-control bg-hos-bg p-3 text-hos-base text-hos-text-primary"
            [maxlength]="max"
            [required]="required()"
            [(ngModel)]="text"
            [attr.aria-describedby]="'request-hint'"
          ></textarea>
          <span id="request-hint" class="text-hos-xs text-hos-text-muted">{{
            'requests.languageHint' | transloco
          }}</span>
        </label>
        <button
          type="submit"
          class="min-h-hos-touch self-start rounded-hos-md bg-hos-tenant-accent px-5 font-semibold text-hos-tenant-on-accent disabled:opacity-60"
          [disabled]="busy() || (required() && !text().trim())"
          data-testid="send-request"
        >
          {{ 'requests.send' | transloco }}
        </button>
      }
      @switch (outcome()?.kind) {
        @case ('sent') {
          <p class="m-0 text-hos-sm" role="status">{{ 'requests.sent' | transloco }}</p>
        }
        @case ('limited') {
          <p class="m-0 rounded-hos-md bg-hos-warning-bg p-3 text-hos-sm" role="alert" data-testid="request-limited">
            {{ 'requests.limited' | transloco: { minutes: retryMinutes() } }}
          </p>
        }
        @case ('failed') {
          <p class="m-0 text-hos-sm text-hos-danger" role="alert">{{ 'requests.failed' | transloco }}</p>
        }
      }
    </form>

    @if (requests.requests(); as list) {
      <section class="flex flex-col gap-3" aria-labelledby="my-requests-heading" aria-live="polite">
        <h2 class="m-0 text-hos-lg font-semibold" id="my-requests-heading">{{ 'requests.mine' | transloco }}</h2>
        @if (list.length === 0) {
          <p class="m-0 text-hos-base text-hos-text-secondary">{{ 'requests.none' | transloco }}</p>
        } @else {
          <ul class="m-0 flex list-none flex-col gap-2 p-0">
            @for (request of list; track request.id) {
              <li
                class="flex flex-col gap-1 rounded-hos-lg border border-hos-border bg-hos-surface p-4"
                [attr.data-request]="request.id"
              >
                <div class="flex items-center justify-between gap-3">
                  <span class="font-medium">{{ 'requests.categories.' + request.category | transloco }}</span>
                  <span class="text-hos-sm font-semibold" data-testid="request-status">
                    {{ 'requests.status.' + request.status | transloco }}
                  </span>
                </div>
                @if (request.description) {
                  <p class="m-0 text-hos-sm text-hos-text-secondary">{{ request.description }}</p>
                }
                <p class="m-0 text-hos-xs text-hos-text-muted">
                  {{ 'requests.sentAt' | transloco: { time: at(request.createdAt) } }}
                </p>
              </li>
            }
          </ul>
        }
      </section>
    } @else if (requests.failed()) {
      <section class="flex flex-col gap-3 rounded-hos-lg border border-hos-border bg-hos-surface p-6" role="alert">
        <p class="m-0 text-hos-base">{{ 'requests.loadFailed' | transloco }}</p>
        <button
          type="button"
          class="min-h-hos-touch self-start rounded-hos-md bg-hos-tenant-accent px-4 font-semibold text-hos-tenant-on-accent"
          (click)="requests.reload()"
        >
          {{ 'common.retry' | transloco }}
        </button>
      </section>
    } @else {
      <div
        class="h-32 animate-pulse rounded-hos-lg bg-hos-skeleton motion-reduce:animate-none"
        role="status"
        [attr.aria-label]="'common.loading' | transloco"
      ></div>
    }
  `,
})
export class RequestsPage implements OnInit {
  protected readonly requests = inject(GuestRequestsStore);
  private readonly stay = inject(GuestStayStore);
  private readonly language = inject(LanguageService);

  protected readonly categories = GUEST_REQUEST_CATEGORIES;
  protected readonly max = DESCRIPTION_MAX;
  protected readonly selected = signal<GuestRequestCategory | null>(null);
  protected readonly text = signal('');
  protected readonly busy = signal(false);
  protected readonly outcome = signal<SendOutcome | null>(null);
  protected readonly required = computed(() => {
    const category = this.selected();
    return category !== null && needsDescription(category);
  });
  protected readonly retryMinutes = computed(() => {
    const outcome = this.outcome();
    return outcome?.kind === 'limited' ? outcome.retryAfterMinutes : 0;
  });

  /** One key per user action: a retry of the same tap (flaky Wi-Fi) is answered once by the server. */
  private key: string | null = null;

  ngOnInit(): void {
    void this.stay.ensureLoaded();
    void this.requests.start();
  }

  protected choose(category: GuestRequestCategory): void {
    this.selected.set(category);
    this.outcome.set(null);
    this.key = null;
  }

  protected async send(): Promise<void> {
    const category = this.selected();
    if (!category || this.busy() || (this.required() && !this.text().trim())) {
      return;
    }

    this.busy.set(true);
    this.key ??= crypto.randomUUID();
    const outcome = await this.requests.send(category, this.text(), this.language.current(), this.key);
    this.outcome.set(outcome);
    if (outcome.kind === 'sent') {
      this.selected.set(null);
      this.text.set('');
    }
    // A new try after a refusal or a failure is a new action; only an interrupted send would reuse the key.
    this.key = null;
    this.busy.set(false);
  }

  protected at(instant: string): string {
    const zone = this.stay.hotel()?.timeZoneId;
    return zone ? formatHotelInstant(instant, zone, this.language.current()) : '';
  }
}
