import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, completeWorkOrder, getWorkOrder, startWorkOrder, WorkOrderResponse } from '@hos/shared/api-client';
import { LanguageService, TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import { RealtimeConnection } from '@hos/shared/realtime';
import {
  EmptyStateComponent,
  LoadErrorComponent,
  IconComponent,
  MatButton,
  MatProgressBar,
  MatSnackBar,
  type IconName,
} from '@hos/shared/ui';
import { formatTime, isNotFound } from '@hos/shared/util';
import { CATEGORY_ICON, placeOf, PRIORITY_TONE, WORK_ORDERS_CHANGED } from '@hos/staff/data-access-maintenance';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { maintenanceErrorKey } from '../shared/maintenance-errors';

/**
 * The technician's work order on the phone (task 2.4): where, what, how urgent, when reported and started; one large
 * button for the next step. Completing it never returns the room to service — the supervisor is asked (task 2.7).
 */
@Component({
  selector: 'hos-work-order-detail-page',
  imports: [
    TranslocoPipe,
    IconComponent,
    MatButton,
    MatProgressBar,
    EmptyStateComponent,
    LoadErrorComponent,
    RouterLink,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'mx-auto flex w-full max-w-xl flex-col gap-4' },
  template: `
    <a
      routerLink="/maintenance/work-orders"
      class="flex min-h-(--touch-target-min) items-center gap-1 self-start text-hos-sm text-hos-text-secondary"
    >
      <hos-icon name="arrow_back" size="sm" />{{ 'maintenance.workOrders.title' | transloco }}
    </a>
    @if (failed() === 'notFound') {
      <hos-empty-state icon="search_off" [title]="'maintenance.detail.notFound' | transloco" />
    } @else if (failed() === 'error') {
      <hos-load-error [message]="'maintenance.detail.loadFailed' | transloco" (retry)="retry()" />
    } @else if (order(); as o) {
      <article
        class="flex flex-col gap-4 rounded-hos-md border border-hos-border bg-hos-surface p-4"
        [attr.data-status]="o.status"
      >
        <header class="flex items-start gap-3">
          <hos-icon [name]="icon(o.category)" size="lg" class="text-hos-text-secondary" />
          <div class="flex flex-1 flex-col gap-1">
            <h1 class="m-0 data-text text-hos-2xl font-semibold">{{ place(o) }}</h1>
            <span class="text-hos-sm text-hos-text-secondary">{{
              'maintenance.category.' + o.category | transloco
            }}</span>
            @if (o.roomInactive) {
              <span
                class="status-inline rounded-hos-sm bg-hos-warning-bg px-2 py-1 text-hos-xs text-hos-warning"
                data-testid="room-inactive"
              >
                <hos-icon name="domain_disabled" size="xs" variant="status" />
                {{ 'maintenance.roomInactive' | transloco }}
              </span>
            }
          </div>
          <span class="status-inline text-hos-sm font-medium" [class]="tone(o.priority)">
            {{ 'maintenance.priority.' + o.priority | transloco }}
          </span>
        </header>
        <p class="m-0 text-hos-md">{{ o.description }}</p>
        <dl class="m-0 grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-hos-sm">
          <dt class="text-hos-text-secondary">{{ 'maintenance.detail.status' | transloco }}</dt>
          <dd class="m-0 font-medium">{{ 'maintenance.status.' + o.status | transloco }}</dd>
          <dt class="text-hos-text-secondary">{{ 'maintenance.detail.reported' | transloco }}</dt>
          <dd class="m-0 data-text">{{ time(o.createdAt) }}</dd>
          @if (o.startedAt) {
            <dt class="text-hos-text-secondary">{{ 'maintenance.detail.started' | transloco }}</dt>
            <dd class="m-0 data-text">{{ time(o.startedAt) }}</dd>
          }
        </dl>
        @if (o.status === 'Assigned') {
          <button
            mat-flat-button
            type="button"
            class="min-h-(--touch-target-min) w-full"
            [disabled]="busy()"
            (click)="step('start')"
          >
            {{ 'maintenance.actions.start' | transloco }}
          </button>
        } @else if (o.status === 'InProgress') {
          <button
            mat-flat-button
            type="button"
            class="min-h-(--touch-target-min) w-full"
            [disabled]="busy()"
            (click)="step('complete')"
          >
            {{ 'maintenance.actions.complete' | transloco }}
          </button>
        } @else if (o.status === 'Completed') {
          <p class="m-0 flex items-center gap-2 text-hos-sm" role="status">
            <hos-icon name="check_circle" size="sm" />{{ 'maintenance.detail.completedHint' | transloco }}
          </p>
        }
      </article>
    } @else {
      <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
    }
  `,
})
export class WorkOrderDetailPage {
  /** Route parameter (component input binding). */
  readonly id = input.required<string>();
  private readonly api = inject(Api);
  private readonly businessDay = inject(BusinessDayStore);
  private readonly languages = inject(LanguageService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);
  protected readonly order = signal<WorkOrderResponse | null>(null);
  protected readonly failed = signal<'notFound' | 'error' | null>(null);
  protected readonly busy = signal(false);
  protected readonly place = placeOf;

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => void this.load(id));
    });
    const unsubscribe = inject(RealtimeConnection).onMessage<{ workOrderId?: string }>(
      WORK_ORDERS_CHANGED,
      (envelope) => {
        if (envelope.data.workOrderId === this.id()) {
          void this.load(this.id());
        }
      },
    );
    inject(DestroyRef).onDestroy(unsubscribe);
  }

  protected retry(): void {
    this.failed.set(null);
    void this.load(this.id());
  }

  protected icon(category: string): IconName {
    return CATEGORY_ICON[category] ?? 'handyman';
  }

  protected tone(priority: string): string {
    return PRIORITY_TONE[priority] ?? 'text-hos-text-secondary';
  }

  protected time(instant: string): string {
    return formatTime(instant, this.languages.current(), this.businessDay.timeZoneId());
  }

  protected async step(action: 'start' | 'complete'): Promise<void> {
    this.busy.set(true);
    try {
      const updated = await this.api.invoke(action === 'start' ? startWorkOrder : completeWorkOrder, { id: this.id() });
      this.order.set(updated);
      this.snackBar.open(this.transloco.translate(`maintenance.done.${action}`), undefined, { duration: 3000 });
    } catch (error) {
      this.snackBar.open(this.transloco.translate(maintenanceErrorKey(error)), undefined, { duration: 5000 });
    } finally {
      this.busy.set(false);
    }
  }

  private async load(id: string): Promise<void> {
    try {
      this.order.set(await this.api.invoke(getWorkOrder, { id }));
      this.failed.set(null);
    } catch (error) {
      // A live update of a shown order that fails keeps the order on screen; the next hint or a retry loads it again.
      if (!this.order() || isNotFound(error)) {
        this.order.set(null);
        this.failed.set(isNotFound(error) ? 'notFound' : 'error');
      }
    }
  }
}
