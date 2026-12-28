import { ChangeDetectionStrategy, Component, computed, inject, input, resource } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, getConciergeConversation, LogInvocationResponse, LogMessageResponse } from '@hos/shared/api-client';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { AuthStore } from '@hos/shared/auth';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';
import { IconComponent, LoadErrorComponent, MatButton, MatProgressBar } from '@hos/shared/ui';
import { formatDate, formatTime, isoDateIn } from '@hos/shared/util';

/** A message with the tool calls of its turn. */
interface Turn {
  readonly message: LogMessageResponse;
  readonly invocations: readonly LogInvocationResponse[];
}

/**
 * One concierge conversation in the log (task 4.6, A7): every message as the AI saw it (redacted), with the provider,
 * tokens and time, and under each reply the tool calls of that turn — read-only, proposed, confirmed, carried out,
 * refused (with the reason), cancelled or expired. Nothing here identifies the guest beyond the room.
 */
@Component({
  selector: 'hos-concierge-conversation-page',
  imports: [RouterLink, TranslocoPipe, IconComponent, LoadErrorComponent, MatButton, MatProgressBar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-4xl flex-col gap-6 p-4 md:p-6">
      <header class="flex flex-col gap-1">
        <a mat-button routerLink="/concierge/log" class="self-start">
          <hos-icon matButtonIcon name="arrow_back" size="sm" />{{ 'concierge.log.back' | transloco }}
        </a>
        <h1 class="m-0 text-hos-2xl font-semibold">
          {{ 'concierge.log.conversationTitle' | transloco: { room: conversation.value()?.summary?.room ?? '–' } }}
        </h1>
        <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'concierge.log.redactedNote' | transloco }}</p>
      </header>

      @if (conversation.error() && !conversation.hasValue()) {
        <hos-load-error [message]="'concierge.loadFailed' | transloco" (retry)="conversation.reload()" />
      } @else if (!conversation.hasValue()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else {
        <ol class="m-0 flex list-none flex-col gap-3 p-0" data-testid="concierge-transcript">
          @for (turn of turns(); track turn.message.id) {
            <li
              class="flex flex-col gap-2 rounded-hos-md border border-hos-border px-4 py-3"
              [class.bg-hos-surface]="turn.message.role === 'Assistant'"
            >
              <div class="flex flex-wrap items-baseline gap-2 text-hos-sm text-hos-text-secondary">
                <span class="font-semibold text-hos-text">{{
                  'concierge.log.roles.' + turn.message.role | transloco
                }}</span>
                @if (turn.message.kind !== 'Text') {
                  <span class="status-inline">
                    <hos-icon [name]="kindIcon(turn.message.kind)" size="sm" variant="status" />{{
                      'concierge.log.kinds.' + turn.message.kind | transloco
                    }}
                  </span>
                }
                <span>{{ timeText(turn.message.createdAt) }}</span>
                @if (turn.message.provider) {
                  <span>
                    {{
                      'concierge.log.providerLine'
                        | transloco
                          : {
                              provider: turn.message.provider,
                              tokens: turn.message.inputTokens + turn.message.outputTokens,
                              seconds: seconds(turn.message.providerMilliseconds),
                            }
                    }}
                  </span>
                }
              </div>
              <p class="m-0 whitespace-pre-wrap">{{ turn.message.text }}</p>
              @if (turn.invocations.length > 0) {
                <ul
                  class="m-0 flex list-none flex-col gap-1 p-0"
                  [attr.aria-label]="'concierge.log.toolCalls' | transloco"
                >
                  @for (invocation of turn.invocations; track invocation.id) {
                    <li class="flex flex-wrap items-center gap-2 text-hos-sm">
                      <hos-icon [name]="statusIcon(invocation.status)" size="sm" variant="status" />
                      <span class="font-medium">{{ 'concierge.tools.' + invocation.tool | transloco }}</span>
                      <span>{{ 'concierge.log.statuses.' + invocation.status | transloco }}</span>
                      @if (invocation.failureCode) {
                        <span class="text-hos-text-secondary">— {{ reason(invocation.failureCode) | transloco }}</span>
                      }
                      @if (invocation.details?.total) {
                        <span class="data-text">{{ invocation.details.total }} {{ invocation.details.currency }}</span>
                      }
                    </li>
                  }
                </ul>
              }
            </li>
          }
        </ol>
      }
    </div>
  `,
})
export class ConciergeConversationPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly language = inject(LanguageService);
  private readonly businessDay = inject(BusinessDayStore);

  /** The conversation's id (route parameter). */
  readonly id = input.required<string>();

  protected readonly conversation = resource({
    params: () => ({ key: this.auth.contextKey(), id: this.id() }),
    loader: ({ params }) => this.api.invoke(getConciergeConversation, { id: params.id }),
  });

  protected readonly turns = computed<Turn[]>(() => {
    const value = this.conversation.value();
    if (!value) {
      return [];
    }
    return value.messages.map((message) => ({
      message,
      invocations: value.invocations.filter((invocation) => invocation.messageId === message.id),
    }));
  });

  protected timeText(instant: string): string {
    return `${formatDate(isoDateIn(instant, this.businessDay.timeZoneId()), this.language.current(), { year: false })} ${formatTime(instant, this.language.current(), this.businessDay.timeZoneId())}`;
  }

  protected seconds(milliseconds: number): string {
    return new Intl.NumberFormat(this.language.current(), { maximumFractionDigits: 1 }).format(milliseconds / 1000);
  }

  protected kindIcon(kind: string): 'emergency_home' | 'help' | 'block' | 'cloud_off' {
    return kind === 'Emergency'
      ? 'emergency_home'
      : kind === 'NotKnown'
        ? 'help'
        : kind === 'LimitReached'
          ? 'block'
          : 'cloud_off';
  }

  protected statusIcon(
    status: string,
  ): 'check_circle' | 'block' | 'schedule' | 'cancel' | 'error' | 'search' | 'pending' {
    switch (status) {
      case 'Executed':
        return 'check_circle';
      case 'Rejected':
        return 'block';
      case 'Expired':
        return 'schedule';
      case 'Cancelled':
        return 'cancel';
      case 'Failed':
        return 'error';
      case 'Proposed':
      case 'Confirmed':
      case 'AwaitingReception':
        return 'pending';
      default:
        return 'search';
    }
  }

  /** A refusal or failure in words; codes the screen does not know read as "refused by the hotel's rules". */
  protected reason(code: string): string {
    const known = [
      'concierge.unknown_tool',
      'concierge.tool_not_allowed',
      'concierge.invalid_arguments',
      'dining.item_unavailable',
      'dining.sold_out',
      'dining.mixed_outlets',
      'guest-services.too_many_requests',
      'guest.access_ended',
    ];
    return `concierge.log.reasons.${known.includes(code) ? code.replaceAll('.', '_').replaceAll('-', '_') : 'other'}`;
  }
}
