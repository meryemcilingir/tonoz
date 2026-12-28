import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { CleaningTaskResponse } from '@hos/shared/api-client';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';
import { AutomationOriginComponent, IconComponent, type IconName } from '@hos/shared/ui';
import { AuthStore } from '@hos/shared/auth';
import { formatTime } from '@hos/shared/util';
import { hhmm } from '@hos/staff/data-access-housekeeping';
import { BusinessDayStore } from '@hos/staff/data-access-operations';

const CLEANLINESS_ICON: Readonly<Record<string, IconName>> = {
  Dirty: 'cleaning_services',
  Cleaning: 'autorenew',
  Clean: 'check',
  Inspected: 'verified',
};

/** Colour = meaning (design-tokens.md §6): Dirty and Cleaning carry colour; Clean and Inspected stay neutral. */
const CLEANLINESS_TONE: Readonly<Record<string, string>> = {
  Dirty: 'text-hos-clean-dirty',
  Cleaning: 'text-hos-clean-cleaning',
  Clean: 'text-hos-text-muted',
  Inspected: 'text-hos-text-secondary',
};

/**
 * The head of a cleaning task card: big room number, task type, the guest's arrival (ETA) when one is expected today,
 * the room's cleanliness and the supervisor's notes of a touch-up. Actions are projected below (`<ng-content>`).
 */
@Component({
  selector: 'hos-task-card',
  imports: [TranslocoPipe, IconComponent, AutomationOriginComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block' },
  template: `
    @let t = task();
    <article
      class="flex flex-col gap-3 rounded-hos-md border border-hos-border bg-hos-surface p-4"
      [class.border-s-(length:--room-state-stripe)]="t.arrivalToday"
      [class.border-s-hos-warning]="t.arrivalToday"
      [attr.data-task-room]="t.roomNumber"
      [attr.data-task-status]="t.status"
      [attr.aria-label]="
        ('housekeeping.task.label' | transloco: { room: t.roomNumber }) +
        ', ' +
        ('housekeeping.type.' + t.type | transloco)
      "
    >
      <div class="flex items-start gap-3">
        <span class="data-text text-hos-2xl font-semibold leading-none">{{ t.roomNumber }}</span>
        <div class="flex min-w-0 flex-1 flex-col gap-1">
          <span class="text-hos-md font-medium">{{ 'housekeeping.type.' + t.type | transloco }}</span>
          @if (t.roomCleanliness; as state) {
            <span class="status-inline" [class]="tone(state)">
              <hos-icon [name]="icon(state)" size="sm" variant="status" />{{ 'board.cleanliness.' + state | transloco }}
            </span>
          }
        </div>
        @if (t.arrivalToday) {
          <span
            class="status-inline rounded-hos-sm bg-hos-warning-bg px-2 py-1 text-hos-warning"
            data-testid="task-arrival"
          >
            <hos-icon name="login" size="sm" variant="status" />
            @if (eta(); as eta) {
              {{ 'housekeeping.task.arrivalAt' | transloco: { eta } }}
            } @else {
              {{ 'housekeeping.task.arrivalToday' | transloco }}
            }
          </span>
        }
      </div>
      @if (t.privacy === 'DoNotDisturb' || t.privacy === 'MakeUpRoom' || earlyCheckIn()) {
        <div class="flex flex-wrap gap-2">
          @if (t.privacy === 'DoNotDisturb') {
            <span
              class="status-inline rounded-hos-sm bg-hos-privacy-dnd-bg px-2 py-1 text-hos-privacy-dnd"
              role="status"
              data-testid="task-dnd"
            >
              <hos-icon name="do_not_disturb_on" size="sm" variant="status" />{{
                'housekeeping.task.doNotDisturb' | transloco
              }}
            </span>
          } @else if (t.privacy === 'MakeUpRoom') {
            <span
              class="status-inline rounded-hos-sm bg-hos-privacy-mur-bg px-2 py-1 text-hos-privacy-mur"
              data-testid="task-mur"
            >
              <hos-icon name="cleaning_services" size="sm" variant="status" />{{
                'housekeeping.task.makeUpRoom' | transloco
              }}
            </span>
          }
          @if (earlyCheckIn(); as time) {
            <span
              class="status-inline rounded-hos-sm bg-hos-warning-bg px-2 py-1 text-hos-warning"
              data-testid="task-early-check-in"
            >
              <hos-icon name="schedule" size="sm" variant="status" />{{
                'housekeeping.task.earlyCheckIn' | transloco: { time }
              }}
            </span>
          }
        </div>
      }
      @if (reasons().length) {
        <p class="m-0 text-hos-xs text-hos-text-secondary" data-testid="priority-reasons">
          {{ 'housekeeping.priority.why' | transloco }}
          @for (reason of reasons(); track reason.code; let last = $last) {
            {{ 'housekeeping.priority.reasons.' + reason.code | transloco }}{{ last ? '' : ' · ' }}
          }
        </p>
      }
      @if (t.automation; as origin) {
        <hos-automation-origin [origin]="origin" [canOpen]="canOpenAutomations()" />
      }
      @if (t.notes) {
        <p class="m-0 rounded-hos-sm bg-hos-surface-subtle px-3 py-2 text-hos-sm">
          <span class="font-medium">{{ 'housekeeping.task.notes' | transloco }}:</span> {{ t.notes }}
        </p>
      }
      <ng-content />
    </article>
  `,
})
export class TaskCardComponent {
  readonly task = input.required<CleaningTaskResponse>();
  private readonly businessDay = inject(BusinessDayStore, { optional: true });
  private readonly language = inject(LanguageService);
  private readonly auth = inject(AuthStore, { optional: true });
  /** H5 (task 5.8): what puts the task this high — every part of its score but the type's base. */
  protected readonly reasons = computed(() =>
    (this.task().priorityReasons ?? []).filter((reason) => reason.code !== 'type'),
  );
  /** Task 5.5: a manager opens the automation run behind a task. */
  protected readonly canOpenAutomations = computed(() => this.auth?.permissionSet().has('automations.manage') ?? false);
  protected readonly eta = computed(() => hhmm(this.task().expectedArrivalTime));
  /** The time the arriving guest wants the room (task 3.3), in the hotel's time zone. */
  protected readonly earlyCheckIn = computed(() => {
    const at = this.task().earlyCheckInAt;
    return at ? formatTime(at, this.language.current(), this.businessDay?.timeZoneId() ?? null) : null;
  });
  protected icon(state: string): IconName {
    return CLEANLINESS_ICON[state] ?? 'help';
  }
  protected tone(state: string): string {
    return CLEANLINESS_TONE[state] ?? 'text-hos-text-muted';
  }
}
