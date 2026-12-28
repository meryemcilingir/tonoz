import { ChangeDetectionStrategy, Component, computed, inject, resource, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  Api,
  ConciergeDayResponse,
  ConversationSummaryResponse,
  getConciergeMetrics,
  listConciergeConversations,
} from '@hos/shared/api-client';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { AuthStore } from '@hos/shared/auth';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';
import {
  EmptyStateComponent,
  IconComponent,
  LoadErrorComponent,
  MatButton,
  MatFormField,
  MatInput,
  MatLabel,
  MatOption,
  MatProgressBar,
  MatSelect,
} from '@hos/shared/ui';
import { formatDate, formatTime, isoDateIn } from '@hos/shared/util';

/** Outcomes a manager filters the log by (the server's names). */
export const LOG_OUTCOMES = ['Emergency', 'NotKnown', 'LimitReached', 'Rejected', 'Executed'] as const;

/**
 * Concierge log (task 4.6, A7; `concierge.logs.view`): the last seven days in numbers — chats, guest messages, actions
 * carried out and refused, "I don't know", limits, emergencies, tokens and the provider's reply time — and the
 * conversations, filtered by date and outcome. Every text is the redacted one the AI saw; the guest's own words stay with
 * the guest app and the request queue.
 */
@Component({
  selector: 'hos-concierge-log-page',
  imports: [
    FormsModule,
    RouterLink,
    TranslocoPipe,
    IconComponent,
    EmptyStateComponent,
    LoadErrorComponent,
    MatButton,
    MatFormField,
    MatLabel,
    MatInput,
    MatSelect,
    MatOption,
    MatProgressBar,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-6xl flex-col gap-6 p-4 md:p-6">
      <header>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'concierge.log.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'concierge.log.subtitle' | transloco }}</p>
      </header>

      <section class="flex flex-col gap-3" aria-labelledby="concierge-week">
        <h2 id="concierge-week" class="m-0 text-hos-lg font-semibold">{{ 'concierge.log.week' | transloco }}</h2>
        @if (metrics.error() && !metrics.hasValue()) {
          <hos-load-error [message]="'concierge.loadFailed' | transloco" (retry)="metrics.reload()" />
        } @else if (!metrics.hasValue()) {
          <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
        } @else {
          <dl class="m-0 grid grid-cols-2 gap-3 md:grid-cols-4" data-testid="concierge-totals">
            @for (tile of tiles(); track tile.key) {
              <div class="rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3">
                <dt class="text-hos-sm text-hos-text-secondary">
                  {{ 'concierge.log.totals.' + tile.key | transloco }}
                </dt>
                <dd class="m-0 data-text text-hos-xl font-semibold">{{ tile.value }}</dd>
              </div>
            }
          </dl>
          <!-- Scrolls sideways on a phone: focusable so a keyboard can scroll it too. -->
          <div
            class="overflow-x-auto"
            tabindex="0"
            role="region"
            [attr.aria-label]="'concierge.log.daysCaption' | transloco"
          >
            <table class="w-full border-collapse text-hos-sm" data-testid="concierge-days">
              <caption class="sr-only">
                {{
                  'concierge.log.daysCaption' | transloco
                }}
              </caption>
              <thead>
                <tr class="text-left text-hos-text-secondary">
                  @for (column of columns; track column) {
                    <th scope="col" class="border-b border-hos-border px-2 py-1 font-medium">
                      {{ 'concierge.log.columns.' + column | transloco }}
                    </th>
                  }
                </tr>
              </thead>
              <tbody>
                @for (day of metrics.value()!.days; track day.day) {
                  <tr>
                    <th scope="row" class="border-b border-hos-border px-2 py-1 text-left font-normal">
                      {{ dateText(day.day) }}
                    </th>
                    <td class="data-text border-b border-hos-border px-2 py-1">{{ day.conversations }}</td>
                    <td class="data-text border-b border-hos-border px-2 py-1">{{ day.guestMessages }}</td>
                    <td class="data-text border-b border-hos-border px-2 py-1">
                      {{ day.executed }} / {{ day.proposals }}
                    </td>
                    <td class="data-text border-b border-hos-border px-2 py-1">{{ day.rejected }}</td>
                    <td class="data-text border-b border-hos-border px-2 py-1">{{ day.notKnown }}</td>
                    <td class="data-text border-b border-hos-border px-2 py-1">{{ day.limitHits }}</td>
                    <td class="data-text border-b border-hos-border px-2 py-1">{{ day.emergencies }}</td>
                    <td class="data-text border-b border-hos-border px-2 py-1">
                      {{ number(day.inputTokens + day.outputTokens) }}
                    </td>
                    <td class="data-text border-b border-hos-border px-2 py-1">
                      {{ day.averageMilliseconds === null ? '–' : seconds(day.averageMilliseconds) }}
                      @if (day.p95Milliseconds !== null) {
                        <span class="text-hos-text-secondary">({{ seconds(day.p95Milliseconds) }})</span>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </section>

      <section class="flex flex-col gap-3" aria-labelledby="concierge-conversations">
        <h2 id="concierge-conversations" class="m-0 text-hos-lg font-semibold">
          {{ 'concierge.log.conversations' | transloco }}
        </h2>
        <form class="flex flex-wrap items-start gap-3" (ngSubmit)="apply()">
          <mat-form-field class="w-44">
            <mat-label>{{ 'concierge.log.from' | transloco }}</mat-label>
            <input matInput type="date" name="from" [(ngModel)]="fromDraft" />
          </mat-form-field>
          <mat-form-field class="w-44">
            <mat-label>{{ 'concierge.log.to' | transloco }}</mat-label>
            <input matInput type="date" name="to" [(ngModel)]="toDraft" />
          </mat-form-field>
          <mat-form-field class="w-56">
            <mat-label>{{ 'concierge.log.outcome' | transloco }}</mat-label>
            <mat-select name="outcome" [(ngModel)]="outcomeDraft">
              <mat-option [value]="null">{{ 'concierge.log.allOutcomes' | transloco }}</mat-option>
              @for (outcome of outcomes; track outcome) {
                <mat-option [value]="outcome">{{ 'concierge.log.outcomes.' + outcome | transloco }}</mat-option>
              }
            </mat-select>
          </mat-form-field>
          <button mat-flat-button type="submit" class="mt-2">{{ 'concierge.log.apply' | transloco }}</button>
        </form>

        @if (conversations.error() && !conversations.hasValue()) {
          <hos-load-error [message]="'concierge.loadFailed' | transloco" (retry)="conversations.reload()" />
        } @else if (!conversations.hasValue()) {
          <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
        } @else if (items().length === 0) {
          <hos-empty-state icon="forum" [title]="'concierge.log.empty' | transloco" />
        } @else {
          <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="concierge-conversations">
            @for (item of items(); track item.id) {
              <li>
                <a
                  class="flex flex-wrap items-center gap-3 rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3 text-inherit no-underline hover:bg-hos-surface-hover"
                  [routerLink]="['/concierge/log', item.id]"
                >
                  <span class="data-text font-semibold">{{ item.room ?? '–' }}</span>
                  <span class="text-hos-sm text-hos-text-secondary">{{ item.language.toUpperCase() }}</span>
                  <span class="min-w-0 flex-1 text-hos-sm">
                    {{
                      'concierge.log.counts'
                        | transloco: { messages: item.messages, executed: item.executed, proposals: item.proposals }
                    }}
                  </span>
                  @if (item.emergencies > 0) {
                    <span class="status-inline text-hos-sm text-hos-danger">
                      <hos-icon name="emergency_home" size="sm" variant="status" />{{
                        'concierge.log.outcomes.Emergency' | transloco
                      }}
                    </span>
                  }
                  @if (item.rejected > 0) {
                    <span class="status-inline text-hos-sm">
                      <hos-icon name="block" size="sm" variant="status" />{{
                        'concierge.log.rejectedCount' | transloco: { count: item.rejected }
                      }}
                    </span>
                  }
                  @if (item.notKnown > 0) {
                    <span class="status-inline text-hos-sm">
                      <hos-icon name="help" size="sm" variant="status" />{{
                        'concierge.log.notKnownCount' | transloco: { count: item.notKnown }
                      }}
                    </span>
                  }
                  <span class="text-hos-sm text-hos-text-secondary">{{ timeText(item.lastMessageAt) }}</span>
                </a>
              </li>
            }
          </ul>
          @if (conversations.value()!.hasMore) {
            <button mat-button type="button" class="self-start" (click)="more()">
              {{ 'concierge.log.more' | transloco }}
            </button>
          }
        }
      </section>
    </div>
  `,
})
export class ConciergeLogPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly language = inject(LanguageService);
  private readonly businessDay = inject(BusinessDayStore);

  protected readonly outcomes = LOG_OUTCOMES;
  protected readonly columns = [
    'day',
    'conversations',
    'messages',
    'actions',
    'rejected',
    'notKnown',
    'limits',
    'emergencies',
    'tokens',
    'replyTime',
  ] as const;

  protected fromDraft = '';
  protected toDraft = '';
  protected outcomeDraft: string | null = null;
  private readonly filter = signal<{ from: string; to: string; outcome: string | null; pages: number }>({
    from: '',
    to: '',
    outcome: null,
    pages: 1,
  });

  protected readonly metrics = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(getConciergeMetrics, { days: 7 }),
  });

  protected readonly conversations = resource({
    params: () => ({ key: this.auth.contextKey(), filter: this.filter() }),
    loader: async ({ params }) => {
      const pages = await Promise.all(
        Array.from({ length: params.filter.pages }, (_, page) =>
          this.api.invoke(listConciergeConversations, {
            from: params.filter.from || undefined,
            to: params.filter.to || undefined,
            outcome: params.filter.outcome ?? undefined,
            page,
          }),
        ),
      );
      return { items: pages.flatMap((page) => page.items), hasMore: pages[pages.length - 1]?.hasMore ?? false };
    },
  });

  protected readonly items = computed<readonly ConversationSummaryResponse[]>(
    () => this.conversations.value()?.items ?? [],
  );

  protected readonly tiles = computed(() => {
    const value = this.metrics.value();
    if (!value) {
      return [];
    }
    const sum = (pick: (day: ConciergeDayResponse) => number) =>
      value.days.reduce((total, day) => total + pick(day), 0);
    return [
      { key: 'conversations', value: this.number(sum((day) => day.conversations)) },
      { key: 'executed', value: this.number(sum((day) => day.executed)) },
      { key: 'rejected', value: this.number(sum((day) => day.rejected)) },
      { key: 'emergencies', value: this.number(sum((day) => day.emergencies)) },
      { key: 'notKnown', value: this.number(sum((day) => day.notKnown)) },
      { key: 'limits', value: this.number(sum((day) => day.limitHits)) },
      {
        key: 'tokensToday',
        value: `${this.number(value.tenantTokensToday)} / ${this.number(value.tenantDailyTokenCap)}`,
      },
      { key: 'tokensWeek', value: this.number(sum((day) => day.inputTokens + day.outputTokens)) },
    ];
  });

  protected apply(): void {
    this.filter.set({ from: this.fromDraft, to: this.toDraft, outcome: this.outcomeDraft, pages: 1 });
  }

  protected more(): void {
    this.filter.update((filter) => ({ ...filter, pages: filter.pages + 1 }));
  }

  protected dateText(date: string): string {
    return formatDate(date, this.language.current(), { year: false });
  }

  protected timeText(instant: string): string {
    return `${formatDate(isoDateIn(instant, this.businessDay.timeZoneId()), this.language.current(), { year: false })} ${formatTime(instant, this.language.current(), this.businessDay.timeZoneId())}`;
  }

  protected number(value: number): string {
    return new Intl.NumberFormat(this.language.current()).format(value);
  }

  protected seconds(milliseconds: number): string {
    return `${new Intl.NumberFormat(this.language.current(), { maximumFractionDigits: 1 }).format(milliseconds / 1000)} s`;
  }
}
