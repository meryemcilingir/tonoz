import {
  afterRenderEffect,
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  OnInit,
  signal,
  viewChild,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ChatMessageResponse, ProposalResponse } from '@hos/shared/api-client';
import { GuestConciergeStore, GuestStayStore, formatHotelInstant } from '@hos/guest/data-access';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';
import { formatMoney } from '@hos/shared/util';

// Button and link styles of the guest app (design tokens only).
const BUTTON_PRIMARY =
  'min-h-hos-touch rounded-hos-md bg-hos-tenant-accent px-4 font-semibold text-hos-tenant-on-accent disabled:opacity-50';
const BUTTON_SECONDARY =
  'min-h-hos-touch rounded-hos-md border border-hos-border-strong bg-hos-surface px-4 font-semibold text-hos-text-primary';
const BUTTON_DANGER =
  'inline-flex min-h-hos-touch items-center self-start rounded-hos-md bg-hos-danger px-4 font-semibold text-hos-on-danger no-underline';
const LINK = 'self-start font-medium text-hos-text-primary underline min-h-hos-touch inline-flex items-center';

/** A message with the suggestions the concierge made in it. */
interface Turn {
  readonly message: ChatMessageResponse;
  readonly proposals: readonly ProposalResponse[];
}

/** A line of an order card: what the server priced. */
interface CardLine {
  readonly name: string;
  readonly quantity: number;
  readonly lineTotal: string;
}

/**
 * The concierge chat (task 4.8, ADR-0033). Without the guest's consent to AI processing an opt-in card comes first —
 * what it means, both answers alike, nothing chosen in advance (A13); "No thanks" leaves "write to reception". Answers
 * arrive whole after a typing indicator (no streaming in v0.3). Anything that would change something is a card with
 * the hotel's own prices and the guest's room: only **Confirm** carries it out (A3). An emergency shows the number to call
 * (A11). A simulated concierge says so.
 */
@Component({
  selector: 'hos-guest-concierge',
  imports: [TranslocoPipe, RouterLink, FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'flex flex-col gap-4' },
  template: `
    <header class="flex flex-col gap-1">
      <h1 class="m-0 font-hos-brand text-hos-2xl font-semibold">{{ 'concierge.title' | transloco }}</h1>
      @if (chat.conversation()?.simulated) {
        <p class="m-0 text-hos-sm text-hos-text-secondary" data-testid="concierge-simulated">
          {{ 'concierge.simulated' | transloco }}
        </p>
      }
    </header>

    @if (chat.loadFailed() && !chat.conversation()) {
      <section class="flex flex-col gap-3 rounded-hos-lg border border-hos-border bg-hos-surface p-5" role="alert">
        <p class="m-0">{{ 'concierge.loadFailed' | transloco }}</p>
        <button type="button" class="${BUTTON_SECONDARY}" (click)="chat.load()">
          {{ 'common.retry' | transloco }}
        </button>
      </section>
    } @else if (!chat.conversation()) {
      <div
        class="h-40 animate-pulse rounded-hos-lg bg-hos-skeleton motion-reduce:animate-none"
        role="status"
        [attr.aria-label]="'common.loading' | transloco"
      ></div>
    } @else if (!chat.conversation()!.enabled) {
      <section class="flex flex-col gap-3 rounded-hos-lg border border-hos-border bg-hos-surface p-5">
        <p class="m-0">{{ 'concierge.off' | transloco }}</p>
        <a routerLink="/requests" class="${LINK}">{{ 'concierge.writeToReception' | transloco }}</a>
      </section>
    } @else if (chat.conversation()!.consentRequired && chat.conversation()!.messages.length === 0) {
      <section
        class="flex flex-col gap-3 rounded-hos-lg border border-hos-border bg-hos-surface p-5"
        aria-labelledby="concierge-consent-title"
        data-testid="concierge-consent"
      >
        <h2 id="concierge-consent-title" class="m-0 text-hos-lg font-semibold">
          {{ 'concierge.consent.title' | transloco }}
        </h2>
        <p class="m-0">{{ 'concierge.consent.what' | transloco }}</p>
        <ul class="m-0 flex flex-col gap-1 ps-5 text-hos-sm">
          <li>{{ 'concierge.consent.removed' | transloco }}</li>
          <li>{{ 'concierge.consent.confirm' | transloco }}</li>
          <li>{{ 'concierge.consent.withdraw' | transloco }}</li>
        </ul>
        @if (chat.declined()) {
          <p class="m-0 text-hos-sm" role="status">{{ 'concierge.consent.declined' | transloco }}</p>
        }
        <div class="flex flex-wrap gap-3">
          <!-- Both answers look alike and neither is chosen in advance (A13: no dark pattern). -->
          <button type="button" class="${BUTTON_SECONDARY}" (click)="chat.allow()" data-testid="concierge-allow">
            {{ 'concierge.consent.allow' | transloco }}
          </button>
          <button type="button" class="${BUTTON_SECONDARY}" (click)="chat.decline()" data-testid="concierge-decline">
            {{ 'concierge.consent.noThanks' | transloco }}
          </button>
        </div>
        <a routerLink="/requests" class="${LINK}" data-testid="concierge-write-to-reception">{{
          'concierge.writeToReception' | transloco
        }}</a>
      </section>
    } @else {
      <ol class="m-0 flex list-none flex-col gap-3 p-0" data-testid="concierge-messages" aria-live="polite">
        @for (turn of turns(); track turn.message.id) {
          <li
            class="flex flex-col gap-2"
            [class.items-end]="turn.message.role === 'Guest'"
            [attr.data-kind]="turn.message.kind"
            [attr.data-role]="turn.message.role"
          >
            @if (turn.message.kind === 'Emergency') {
              <div
                class="flex max-w-full flex-col gap-2 rounded-hos-lg border-2 border-hos-danger bg-hos-danger-bg p-4 text-hos-danger"
                role="alert"
                data-testid="concierge-emergency"
              >
                <p class="m-0 font-semibold" dir="auto">{{ turn.message.text }}</p>
                <a [href]="'tel:' + emergencyNumber()" class="${BUTTON_DANGER}">
                  {{ 'concierge.call' | transloco: { number: emergencyNumber() } }}
                </a>
              </div>
            } @else {
              <p
                class="m-0 max-w-[85%] rounded-hos-lg px-4 py-2 whitespace-pre-wrap"
                [class]="
                  turn.message.role === 'Guest'
                    ? 'bg-hos-tenant-accent text-hos-tenant-on-accent'
                    : 'border border-hos-border bg-hos-surface'
                "
                dir="auto"
              >
                <span class="sr-only">{{ 'concierge.roles.' + turn.message.role | transloco }}: </span
                >{{ turn.message.text }}
              </p>
            }
            @for (proposal of turn.proposals; track proposal.id) {
              <section
                class="flex w-full flex-col gap-2 rounded-hos-lg border border-hos-tenant-accent bg-hos-surface p-4"
                [attr.aria-label]="'concierge.cards.' + kind(proposal) + '.title' | transloco"
                [attr.data-proposal]="proposal.tool"
                [attr.data-status]="status(proposal)"
              >
                <h2 class="m-0 text-hos-base font-semibold">
                  {{ 'concierge.cards.' + kind(proposal) + '.title' | transloco }}
                </h2>
                @switch (kind(proposal)) {
                  @case ('room-service-order') {
                    <ul class="m-0 flex list-none flex-col gap-1 p-0 text-hos-sm">
                      @for (line of lines(proposal); track $index) {
                        <li class="flex justify-between gap-3">
                          <span>{{ line.quantity }} × {{ line.name }}</span>
                          <span class="data-text">{{ money(line.lineTotal, proposal) }}</span>
                        </li>
                      }
                    </ul>
                    <p class="m-0 flex justify-between gap-3 font-semibold">
                      <span>{{ 'concierge.cards.room-service-order.total' | transloco }}</span>
                      <span class="data-text" data-testid="concierge-total">{{
                        money(proposal.details.total, proposal)
                      }}</span>
                    </p>
                    @if (proposal.details.room) {
                      <p class="m-0 text-hos-sm text-hos-text-secondary">
                        {{ 'concierge.cards.room-service-order.room' | transloco: { room: proposal.details.room } }}
                      </p>
                    }
                    @if (proposal.details.allergenWarnings?.length) {
                      <p class="m-0 text-hos-sm font-medium text-hos-warning">
                        {{ 'concierge.cards.room-service-order.allergens' | transloco: { list: allergens(proposal) } }}
                      </p>
                    }
                  }
                  @case ('service-request') {
                    <p class="m-0 text-hos-sm font-medium">
                      {{ 'requests.categories.' + proposal.details.category | transloco }}
                    </p>
                    <p class="m-0 text-hos-sm" dir="auto">{{ proposal.details.description }}</p>
                  }
                  @case ('privacy') {
                    <p class="m-0 text-hos-sm">
                      {{ 'roomPrivacy.states.' + proposal.details.state + '.title' | transloco }}
                    </p>
                  }
                  @case ('late-check-out') {
                    <p class="m-0 text-hos-sm">
                      {{
                        (proposal.details.time
                          ? 'concierge.cards.late-check-out.until'
                          : 'concierge.cards.late-check-out.any'
                        ) | transloco: { time: proposal.details.time }
                      }}
                    </p>
                    <p class="m-0 text-hos-xs text-hos-text-secondary">
                      {{ 'concierge.cards.late-check-out.decides' | transloco }}
                    </p>
                  }
                  @case ('handover') {
                    <p class="m-0 text-hos-sm">{{ 'concierge.cards.handover.text' | transloco }}</p>
                  }
                }
                @switch (status(proposal)) {
                  @case ('Proposed') {
                    <div class="flex flex-wrap items-center gap-3">
                      <button
                        type="button"
                        class="${BUTTON_PRIMARY}"
                        (click)="chat.confirm(proposal.id)"
                        data-testid="concierge-confirm"
                      >
                        {{ 'concierge.confirm' | transloco }}
                      </button>
                      <button type="button" class="${BUTTON_SECONDARY}" (click)="chat.cancel(proposal.id)">
                        {{ 'concierge.notNow' | transloco }}
                      </button>
                      @if (proposal.expiresAt) {
                        <span class="text-hos-xs text-hos-text-secondary">
                          {{ 'concierge.validUntil' | transloco: { time: time(proposal.expiresAt) } }}
                        </span>
                      }
                    </div>
                  }
                  @default {
                    <p class="m-0 text-hos-sm font-medium" data-testid="concierge-card-status">
                      {{ 'concierge.status.' + status(proposal) | transloco }}
                    </p>
                  }
                }
              </section>
            }
          </li>
        }
        @if (chat.pending(); as text) {
          <li class="flex flex-col items-end gap-2">
            <p
              class="m-0 max-w-[85%] rounded-hos-lg bg-hos-tenant-accent px-4 py-2 text-hos-tenant-on-accent whitespace-pre-wrap"
              dir="auto"
            >
              {{ text }}
            </p>
          </li>
          <li
            class="flex items-center gap-2 text-hos-sm text-hos-text-secondary"
            role="status"
            data-testid="concierge-typing"
          >
            <span class="inline-flex gap-1" aria-hidden="true">
              <span class="size-2 animate-pulse rounded-full bg-hos-text-secondary motion-reduce:animate-none"></span>
              <span
                class="size-2 animate-pulse rounded-full bg-hos-text-secondary [animation-delay:150ms] motion-reduce:animate-none"
              ></span>
              <span
                class="size-2 animate-pulse rounded-full bg-hos-text-secondary [animation-delay:300ms] motion-reduce:animate-none"
              ></span>
            </span>
            {{ 'concierge.typing' | transloco }}
          </li>
        }
        <li #end aria-hidden="true"></li>
      </ol>

      @if (chat.conversation()!.messages.length === 0 && !chat.pending()) {
        <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'concierge.hint' | transloco }}</p>
      }
      @if (chat.problem(); as problem) {
        <p class="m-0 text-hos-sm text-hos-danger" role="alert">{{ 'concierge.problems.' + problem | transloco }}</p>
      }

      <form class="flex items-end gap-2" (ngSubmit)="send()">
        <label class="sr-only" for="concierge-input">{{ 'concierge.label' | transloco }}</label>
        <textarea
          id="concierge-input"
          name="message"
          rows="2"
          maxlength="1000"
          class="min-h-hos-touch flex-1 resize-none rounded-hos-md border border-hos-border bg-hos-surface px-3 py-2 text-hos-base text-hos-text-primary"
          [placeholder]="'concierge.placeholder' | transloco"
          [ngModel]="draft()"
          (ngModelChange)="draft.set($event)"
          (keydown.enter)="enter($event)"
          data-testid="concierge-input"
        ></textarea>
        <button
          type="submit"
          class="${BUTTON_PRIMARY}"
          [disabled]="chat.typing() || !draft().trim()"
          data-testid="concierge-send"
        >
          {{ 'concierge.send' | transloco }}
        </button>
      </form>
      <a routerLink="/requests" class="${LINK} text-hos-sm">{{ 'concierge.writeToReception' | transloco }}</a>
    }
  `,
})
export class ConciergePage implements OnInit {
  protected readonly chat = inject(GuestConciergeStore);
  private readonly stay = inject(GuestStayStore);
  private readonly language = inject(LanguageService);
  private readonly end = viewChild<ElementRef<HTMLElement>>('end');

  protected readonly draft = signal('');

  protected readonly turns = computed<Turn[]>(() => {
    const conversation = this.chat.conversation();
    if (!conversation) {
      return [];
    }
    return conversation.messages.map((message) => ({
      message,
      proposals: conversation.proposals.filter((proposal) => proposal.messageId === message.id),
    }));
  });

  protected readonly emergencyNumber = computed(() => this.chat.conversation()?.emergencyNumber ?? '112');

  constructor() {
    // The newest message stays in view (also while the concierge is typing).
    afterRenderEffect(() => {
      this.turns();
      this.chat.pending();
      this.end()?.nativeElement.scrollIntoView?.({ block: 'end' });
    });
  }

  ngOnInit(): void {
    void this.chat.start();
    void this.stay.load();
  }

  protected async send(): Promise<void> {
    const text = this.draft();
    if (!text.trim()) {
      return;
    }
    this.draft.set('');
    await this.chat.send(text, this.language.current());
  }

  /** Enter sends, Shift+Enter is a new line. */
  protected enter(event: Event): void {
    if (!(event as KeyboardEvent).shiftKey) {
      event.preventDefault();
      void this.send();
    }
  }

  protected kind(proposal: ProposalResponse): string {
    return (proposal.details?.kind as string | undefined) ?? 'handover';
  }

  /** A pending suggestion past its ten minutes reads expired (the server says so too). */
  protected status(proposal: ProposalResponse): string {
    return proposal.status === 'Proposed' && proposal.expiresAt && Date.parse(proposal.expiresAt) <= Date.now()
      ? 'Expired'
      : proposal.status;
  }

  protected lines(proposal: ProposalResponse): CardLine[] {
    return (proposal.details?.lines ?? []) as CardLine[];
  }

  protected money(amount: string, proposal: ProposalResponse): string {
    return formatMoney(amount, (proposal.details?.currency as string | undefined) ?? 'EUR', this.language.current());
  }

  protected allergens(proposal: ProposalResponse): string {
    return ((proposal.details?.allergenWarnings ?? []) as string[]).join(', ');
  }

  protected time(instant: string): string {
    const zone = this.stay.hotel()?.timeZoneId;
    return zone ? formatHotelInstant(instant, zone, this.language.current()) : '';
  }
}
