import { ChangeDetectionStrategy, Component, computed, inject, input, resource, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  ActionResultView,
  Api,
  ExecutionResponse,
  getAutomationExecution,
  listAutomationExecutions,
} from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';
import { EmptyStateComponent, IconComponent, LoadErrorComponent, MatButton, MatProgressBar } from '@hos/shared/ui';
import { formatDate, formatTime, isoDateIn } from '@hos/shared/util';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { triggerKey } from './automation-model';

/** Statuses that did nothing on purpose (not a failure of the hotel's work). */
const SKIPPED = new Set(['SkippedRateLimit', 'SkippedLoop', 'SkippedDepth', 'ConditionFailed']);

/** Where what an action created can be opened (the screens of the module that owns it). */
export function entityLink(result: ActionResultView): string | null {
  if (!result.entityId || result.outcome !== 'Succeeded') {
    return null;
  }
  switch (result.type) {
    case 'create-service-request':
    case 'set-request-priority':
      return '/guest-requests';
    case 'create-hk-task':
      return '/housekeeping/tasks';
    case 'create-work-order':
      return `/maintenance/work-orders/${result.entityId}`;
    default:
      return null;
  }
}

/**
 * The automation run history (task 5.3, AU4, AU10; `automations.manage`): every execution of the property's rules, newest
 * first, 50 a page, optionally of one rule (`?rule=`) — when, which rule and version, on what, and what became of it.
 */
@Component({
  selector: 'hos-automation-executions-page',
  imports: [
    RouterLink,
    TranslocoPipe,
    IconComponent,
    LoadErrorComponent,
    EmptyStateComponent,
    MatButton,
    MatProgressBar,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-5xl flex-col gap-4 p-4 md:p-6">
      <header>
        <a routerLink="/automations" class="text-hos-sm text-hos-text-secondary">{{
          'automations.title' | transloco
        }}</a>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'automations.executions.title' | transloco }}</h1>
      </header>
      @if (page.error() && !page.hasValue()) {
        <hos-load-error [message]="'automations.loadFailed' | transloco" (retry)="page.reload()" />
      } @else if (!page.hasValue()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else if (page.value()!.items.length === 0) {
        <hos-empty-state icon="history" [title]="'automations.executions.empty' | transloco" />
      } @else {
        <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="automation-executions">
          @for (execution of page.value()!.items; track execution.id) {
            <li
              class="flex flex-wrap items-center gap-3 rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3"
            >
              <hos-icon [name]="icon(execution)" size="sm" [class]="tone(execution)" />
              <div class="min-w-0 flex-1">
                <a class="font-medium" [routerLink]="['/automations/executions', execution.id]">{{
                  execution.ruleName
                }}</a>
                <p class="m-0 text-hos-sm text-hos-text-secondary">
                  {{ when(execution) }} · {{ triggerKey(execution.triggerEventType) | transloco }}
                  @if (execution.roomNumber) {
                    · {{ 'automations.executions.room' | transloco: { room: execution.roomNumber } }}
                  }
                </p>
              </div>
              <span class="text-hos-sm">{{ 'automations.status.' + execution.status | transloco }}</span>
            </li>
          }
        </ul>
        <div class="flex gap-2">
          @if (pageIndex() > 0) {
            <button mat-button type="button" (click)="pageIndex.set(pageIndex() - 1)">
              {{ 'automations.executions.newer' | transloco }}
            </button>
          }
          @if (page.value()!.hasMore) {
            <button mat-button type="button" (click)="pageIndex.set(pageIndex() + 1)">
              {{ 'automations.executions.older' | transloco }}
            </button>
          }
        </div>
      }
    </div>
  `,
})
export class AutomationExecutionsPage {
  /** Query parameter: only this rule's executions. */
  readonly rule = input<string | undefined>(undefined);

  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly languages = inject(LanguageService);
  private readonly businessDay = inject(BusinessDayStore);

  protected readonly triggerKey = triggerKey;
  protected readonly pageIndex = signal(0);

  protected readonly page = resource({
    params: () => ({ context: this.auth.contextKey(), rule: this.rule(), page: this.pageIndex() }),
    loader: ({ params }) =>
      this.api.invoke(listAutomationExecutions, { ...(params.rule ? { ruleId: params.rule } : {}), page: params.page }),
  });

  protected when(execution: ExecutionResponse): string {
    const zone = this.businessDay.timeZoneId();
    const language = this.languages.current();
    return `${formatDate(isoDateIn(execution.createdAt, zone), language, { year: false })} ${formatTime(execution.createdAt, language, zone)}`;
  }

  protected icon(execution: ExecutionResponse): 'check_circle' | 'error' | 'block' | 'warning' | 'schedule' {
    return statusIcon(execution.status);
  }

  protected tone(execution: ExecutionResponse): string {
    return statusTone(execution.status);
  }
}

function statusIcon(status: string): 'check_circle' | 'error' | 'block' | 'warning' | 'schedule' {
  if (status === 'Succeeded') {
    return 'check_circle';
  }
  if (status === 'Running') {
    return 'schedule';
  }
  if (status === 'SkippedLoop' || status === 'SkippedDepth') {
    return 'block';
  }
  return SKIPPED.has(status) || status === 'PartiallyFailed' ? 'warning' : 'error';
}

function statusTone(status: string): string {
  if (status === 'Succeeded') {
    return 'text-hos-success';
  }
  return status === 'Failed' ? 'text-hos-danger' : 'text-hos-warning';
}

/**
 * One automation run (task 5.3; the link of every automation notification): the rule and version that ran, the event it
 * ran on, the causation depth, and each action's outcome with a link to what it created.
 */
@Component({
  selector: 'hos-automation-execution-page',
  imports: [RouterLink, TranslocoPipe, IconComponent, LoadErrorComponent, MatProgressBar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-3xl flex-col gap-4 p-4 md:p-6">
      <a routerLink="/automations/executions" class="text-hos-sm text-hos-text-secondary">{{
        'automations.executions.title' | transloco
      }}</a>
      @if (execution.error() && !execution.hasValue()) {
        <hos-load-error [message]="'automations.loadFailed' | transloco" (retry)="execution.reload()" />
      } @else if (!execution.hasValue()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else {
        @let current = execution.value()!;
        <header class="flex items-start gap-3">
          <hos-icon [name]="icon()" [class]="tone()" />
          <div>
            <h1 class="m-0 text-hos-2xl font-semibold">{{ current.ruleName }}</h1>
            <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">
              {{ 'automations.builder.version' | transloco: { version: current.ruleVersion } }} ·
              <a [routerLink]="['/automations', current.ruleId]">{{ 'automations.executions.openRule' | transloco }}</a>
            </p>
          </div>
        </header>
        <dl class="m-0 grid grid-cols-[max-content_1fr] gap-x-4 gap-y-2 text-hos-sm">
          <dt class="text-hos-text-secondary">{{ 'automations.executions.status' | transloco }}</dt>
          <dd class="m-0">{{ 'automations.status.' + current.status | transloco }}</dd>
          <dt class="text-hos-text-secondary">{{ 'automations.executions.trigger' | transloco }}</dt>
          <dd class="m-0">{{ triggerKey(current.triggerEventType) | transloco }}</dd>
          @if (current.roomNumber) {
            <dt class="text-hos-text-secondary">{{ 'automations.executions.roomLabel' | transloco }}</dt>
            <dd class="m-0">{{ current.roomNumber }}</dd>
          }
          <dt class="text-hos-text-secondary">{{ 'automations.executions.depth' | transloco }}</dt>
          <dd class="m-0">
            {{
              (current.depth > 1 ? 'automations.executions.causedByRule' : 'automations.executions.causedByPerson')
                | transloco
            }}
          </dd>
        </dl>
        @if (current.code) {
          <p class="m-0 text-hos-sm">{{ 'automations.codes.' + codeKey(current.code) | transloco }}</p>
        }
        <section class="flex flex-col gap-2" aria-labelledby="actions">
          <h2 id="actions" class="m-0 text-hos-lg font-semibold">{{ 'automations.executions.actions' | transloco }}</h2>
          <ol class="m-0 flex list-none flex-col gap-2 p-0">
            @for (result of current.actions; track result.index) {
              <li class="flex flex-wrap items-center gap-2 rounded-hos-md border border-hos-border px-3 py-2">
                <span class="flex-1">{{ 'automations.actions.' + result.type + '.label' | transloco }}</span>
                <span class="text-hos-sm">{{ 'automations.outcome.' + result.outcome | transloco }}</span>
                @if (result.code) {
                  <span class="w-full text-hos-xs text-hos-text-secondary">{{
                    'automations.codes.' + codeKey(result.code) | transloco
                  }}</span>
                }
                @if (link(result); as target) {
                  <a class="text-hos-sm" [routerLink]="target">{{ 'automations.executions.open' | transloco }}</a>
                }
              </li>
            } @empty {
              <li class="text-hos-sm text-hos-text-secondary">{{ 'automations.executions.noActions' | transloco }}</li>
            }
          </ol>
        </section>
      }
    </div>
  `,
})
export class AutomationExecutionPage {
  readonly id = input.required<string>();

  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);

  protected readonly triggerKey = triggerKey;
  protected readonly execution = resource({
    params: () => ({ context: this.auth.contextKey(), id: this.id() }),
    loader: ({ params }) => this.api.invoke(getAutomationExecution, { id: params.id }),
  });
  protected readonly icon = computed(() => statusIcon(this.execution.value()?.status ?? 'Running'));
  protected readonly tone = computed(() => statusTone(this.execution.value()?.status ?? 'Running'));

  protected link(result: ActionResultView): string | null {
    return entityLink(result);
  }

  /** `automation.owner_lacks_permission` → `owner_lacks_permission`; another module's code → its last part. */
  protected codeKey(code: string): string {
    const known = KNOWN_CODES.has(code);
    return known ? (code.split('.')[1] ?? 'other') : 'other';
  }
}

const KNOWN_CODES = new Set([
  'automation.owner_lacks_permission',
  'automation.subject_missing',
  'automation.action_error',
  'automation.rule_limit_reached',
  'automation.property_limit_reached',
  'automation.loop_prevented',
  'automation.depth_exceeded',
  'automation.rule_invalid',
  'automation.condition_error',
]);
