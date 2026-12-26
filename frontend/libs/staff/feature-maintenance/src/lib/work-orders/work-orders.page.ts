import { ChangeDetectionStrategy, Component, computed, inject, Injector, signal } from '@angular/core';
import { WorkOrderResponse } from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
  EmptyStateComponent,
  IconComponent,
  MatButton,
  MatDialog,
  MatFormField,
  MatLabel,
  MatOption,
  MatProgressBar,
  MatSelect,
  MatSnackBar,
} from '@hos/shared/ui';
import { WO_CREATE, WorkOrdersStore } from '@hos/staff/data-access-maintenance';
import { firstValueFrom } from 'rxjs';
import { maintenanceErrorKey } from '../shared/maintenance-errors';
import { WorkOrderCardComponent } from '../shared/work-order-card.component';
import { ReportWorkOrderDialog, WorkOrderReport } from './report-work-order.dialog';

type View = 'mine' | 'all';

/**
 * Work orders (task 2.4): "Mine" for technicians (start, complete with one large button), "All" for supervisors (assign
 * to a technician of this hotel — the server checks). Anyone with `workorders.create` reports a problem here.
 */
@Component({
  selector: 'hos-work-orders-page',
  imports: [
    TranslocoPipe,
    IconComponent,
    MatButton,
    MatFormField,
    MatLabel,
    MatSelect,
    MatOption,
    MatProgressBar,
    EmptyStateComponent,
    WorkOrderCardComponent,
  ],
  providers: [WorkOrdersStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'mx-auto flex w-full max-w-3xl flex-col gap-4' },
  template: `
    <div class="flex flex-wrap items-center gap-3">
      <h1 class="m-0 flex-1 text-hos-xl font-semibold">{{ 'maintenance.workOrders.title' | transloco }}</h1>
      @if (canCreate()) {
        <button mat-stroked-button type="button" class="min-h-(--touch-target-min)" (click)="report()">
          <hos-icon matButtonIcon name="add" size="sm" />{{ 'maintenance.report.open' | transloco }}
        </button>
      }
    </div>

    @if (store.canExecute() && store.canAssign()) {
      <div class="flex gap-2" role="group" [attr.aria-label]="'maintenance.workOrders.view' | transloco">
        @for (option of views; track option) {
          <!-- The chosen view is filled, the other outlined: pressed state visible, not only announced. -->
          <button
            [matButton]="view() === option ? 'filled' : 'outlined'"
            type="button"
            class="min-h-(--touch-target-min)"
            [attr.aria-pressed]="view() === option"
            (click)="setView(option)"
          >
            {{ 'maintenance.workOrders.' + option | transloco }}
          </button>
        }
      </div>
    }

    @if (store.status() === 'loading') {
      <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
    } @else if (store.status() === 'error') {
      <hos-empty-state icon="cloud_off" [title]="'maintenance.workOrders.error' | transloco">
        <button mat-flat-button type="button" class="mt-2" data-testid="load-error-retry" (click)="store.load()">
          {{ 'common.retry' | transloco }}
        </button>
      </hos-empty-state>
    } @else {
      @if (orders().length) {
        <ul class="m-0 flex list-none flex-col gap-3 p-0">
          @for (order of orders(); track order.id) {
            <li>
              <hos-work-order-card [order]="order">
                @if (view() === 'all' && order.status !== 'InProgress') {
                  <mat-form-field class="w-full" subscriptSizing="dynamic">
                    <mat-label>{{ 'maintenance.workOrders.assignTo' | transloco }}</mat-label>
                    <mat-select
                      [value]="order.assigneeId"
                      [disabled]="store.busyId() === order.id"
                      (selectionChange)="assign(order, $event.value)"
                    >
                      @for (assignee of store.assignees(); track assignee.id) {
                        <mat-option [value]="assignee.id">{{ assignee.displayName }}</mat-option>
                      }
                    </mat-select>
                  </mat-form-field>
                } @else if (view() === 'all' && order.assigneeId) {
                  <p class="m-0 flex items-center gap-2 text-hos-sm">
                    <hos-icon name="person" size="sm" />{{ store.assigneeNames().get(order.assigneeId) }}
                  </p>
                }
                @if (view() === 'mine' && order.status === 'Assigned') {
                  <button
                    mat-flat-button
                    type="button"
                    class="min-h-(--touch-target-min) w-full"
                    [disabled]="store.busyId() === order.id"
                    (click)="step(order, 'start')"
                  >
                    {{ 'maintenance.actions.start' | transloco }}
                  </button>
                } @else if (view() === 'mine' && order.status === 'InProgress') {
                  <button
                    mat-flat-button
                    type="button"
                    class="min-h-(--touch-target-min) w-full"
                    [disabled]="store.busyId() === order.id"
                    (click)="step(order, 'complete')"
                  >
                    {{ 'maintenance.actions.complete' | transloco }}
                  </button>
                }
              </hos-work-order-card>
            </li>
          }
        </ul>
      } @else {
        <hos-empty-state
          icon="task_alt"
          [title]="'maintenance.workOrders.empty' | transloco"
          [description]="'maintenance.workOrders.emptyHint' | transloco"
        />
      }
    }
  `,
})
export class WorkOrdersPage {
  protected readonly store = inject(WorkOrdersStore);
  private readonly auth = inject(AuthStore);
  private readonly dialog = inject(MatDialog);
  private readonly injector = inject(Injector);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);

  protected readonly views: readonly View[] = ['mine', 'all'];
  private readonly chosen = signal<View | null>(null);
  /** Technicians start on their own list, supervisors without execute on all. */
  protected readonly view = computed<View>(() => this.chosen() ?? (this.store.canExecute() ? 'mine' : 'all'));
  protected readonly orders = computed(() => (this.view() === 'mine' ? this.store.mine() : this.store.all()));
  protected readonly canCreate = computed(() => this.auth.permissionSet().has(WO_CREATE));

  protected readonly setView = (view: View) => this.chosen.set(view);

  protected async step(order: WorkOrderResponse, action: 'start' | 'complete'): Promise<void> {
    await this.run(
      () => (action === 'start' ? this.store.start(order.id) : this.store.complete(order.id)),
      `maintenance.done.${action}`,
    );
  }

  protected async assign(order: WorkOrderResponse, assigneeId: string): Promise<void> {
    await this.run(() => this.store.assign(order.id, assigneeId), 'maintenance.done.assign');
  }

  protected async report(): Promise<void> {
    const report = await firstValueFrom(
      this.dialog
        .open<
          ReportWorkOrderDialog,
          unknown,
          WorkOrderReport
        >(ReportWorkOrderDialog, { injector: this.injector, width: '30rem' })
        .afterClosed(),
    );
    if (report) {
      // The work order first (its own Idempotency-Key), then the photo: a refused photo never loses the report.
      await this.run(
        async () => {
          const created = await this.store.create(report.body, crypto.randomUUID());
          if (report.photo) {
            await this.store.addPhoto(created.id, report.photo);
          }
        },
        report.photo ? 'maintenance.done.reportWithPhoto' : 'maintenance.done.report',
      );
    }
  }

  private async run(call: () => Promise<unknown>, done: string): Promise<void> {
    try {
      await call();
      this.snackBar.open(this.transloco.translate(done), undefined, { duration: 3000 });
    } catch (error) {
      this.snackBar.open(this.transloco.translate(maintenanceErrorKey(error)), undefined, { duration: 5000 });
    }
  }
}
