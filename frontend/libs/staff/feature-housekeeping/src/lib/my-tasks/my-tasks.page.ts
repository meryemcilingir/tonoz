import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { CleaningTaskResponse } from '@hos/shared/api-client';
import { TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import { EmptyStateComponent, IconComponent, MatButton, MatProgressBar, MatSnackBar } from '@hos/shared/ui';
import { isDoNotDisturb, MyTasksStore, TaskAction } from '@hos/staff/data-access-housekeeping';
import { housekeepingErrorKey } from '../shared/housekeeping-errors';
import { TaskCardComponent } from '../shared/task-card.component';

/**
 * "My tasks" (task 2.2, apps-pages-and-flows.md §1): the housekeeper's phone screen. One column, the task in progress on
 * top, then the assigned ones in priority order (a room whose guest arrives today first, the earliest ETA first), then
 * open tasks to claim. One large button per card (≥ 44 px, thumb reach); refusals are explained in a snackbar.
 */
@Component({
  selector: 'hos-my-tasks-page',
  imports: [TranslocoPipe, IconComponent, MatButton, MatProgressBar, EmptyStateComponent, TaskCardComponent],
  providers: [MyTasksStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'mx-auto flex w-full max-w-xl flex-col gap-4' },
  template: `
    <h1 class="m-0 text-hos-xl font-semibold">{{ 'housekeeping.myTasks.title' | transloco }}</h1>

    @if (store.status() === 'loading') {
      <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
    } @else if (store.status() === 'error') {
      <hos-empty-state icon="cloud_off" [title]="'housekeeping.myTasks.error' | transloco">
        <button mat-flat-button type="button" class="mt-2" data-testid="load-error-retry" (click)="store.load()">
          {{ 'common.retry' | transloco }}
        </button>
      </hos-empty-state>
    } @else {
      @let groups = store.groups();
      @for (section of sections; track section.key) {
        @let tasks = groups[section.key];
        @if (tasks.length) {
          <section class="flex flex-col gap-3" [attr.aria-labelledby]="'section-' + section.key">
            <h2 [id]="'section-' + section.key" class="m-0 flex items-center gap-2 text-hos-md font-semibold">
              <hos-icon [name]="section.icon" size="sm" />{{ section.title | transloco }}
              <span class="data-text text-hos-sm font-normal text-hos-text-secondary">{{ tasks.length }}</span>
            </h2>
            <ul class="m-0 flex list-none flex-col gap-3 p-0">
              @for (task of tasks; track task.id) {
                <li>
                  <hos-task-card [task]="task">
                    @if (section.action; as action) {
                      <button
                        mat-flat-button
                        type="button"
                        class="w-full min-h-(--touch-target-min)"
                        [disabled]="store.busyId() === task.id"
                        (click)="act(action, task)"
                      >
                        {{ section.button | transloco: { room: task.roomNumber } }}
                      </button>
                    } @else {
                      <p class="m-0 text-hos-sm text-hos-text-secondary">
                        {{ 'housekeeping.myTasks.waitingHint' | transloco }}
                      </p>
                    }
                    @if (section.key === 'current' && isDoNotDisturb(task)) {
                      <!-- H4 (owner, 2026-12-25): the guest asked for privacy while the room is being cleaned. -->
                      <button
                        mat-stroked-button
                        type="button"
                        class="w-full min-h-(--touch-target-min)"
                        data-testid="leave-for-later"
                        [disabled]="store.busyId() === task.id"
                        (click)="act('leave', task)"
                      >
                        {{ 'housekeeping.actions.leave' | transloco }}
                      </button>
                    }
                  </hos-task-card>
                </li>
              }
            </ul>
          </section>
        }
      }
      @if (!groups.current.length && !groups.assigned.length && !groups.claimable.length && !groups.waiting.length) {
        <hos-empty-state
          icon="task_alt"
          [title]="'housekeeping.myTasks.empty' | transloco"
          [description]="'housekeeping.myTasks.emptyHint' | transloco"
        />
      }
    }
  `,
})
export class MyTasksPage {
  protected readonly store = inject(MyTasksStore);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);

  protected readonly sections = [
    {
      key: 'current',
      title: 'housekeeping.myTasks.current',
      icon: 'autorenew',
      action: 'complete',
      button: 'housekeeping.actions.complete',
    },
    {
      key: 'assigned',
      title: 'housekeeping.myTasks.assigned',
      icon: 'assignment_ind',
      action: 'start',
      button: 'housekeeping.actions.start',
    },
    {
      key: 'claimable',
      title: 'housekeeping.myTasks.claimable',
      icon: 'pan_tool',
      action: 'claim',
      button: 'housekeeping.actions.claim',
    },
    // H4: deferred because the guest asked not to be disturbed; they come back by themselves when DND ends.
    { key: 'waiting', title: 'housekeeping.myTasks.waiting', icon: 'do_not_disturb_on', action: null, button: '' },
  ] as const;

  protected readonly isDoNotDisturb = isDoNotDisturb;

  protected async act(action: TaskAction, task: CleaningTaskResponse): Promise<void> {
    try {
      await this.store.act(action, task.id);
      this.snackBar.open(
        this.transloco.translate(`housekeeping.done.${action}`, { room: task.roomNumber }),
        undefined,
        { duration: 3000 },
      );
    } catch (error) {
      this.snackBar.open(this.transloco.translate(housekeepingErrorKey(error)), undefined, { duration: 5000 });
    }
  }
}
