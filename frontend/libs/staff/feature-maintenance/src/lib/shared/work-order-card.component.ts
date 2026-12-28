import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WorkOrderResponse } from '@hos/shared/api-client';
import { TranslocoPipe } from '@hos/shared/i18n';
import { AutomationOriginComponent, IconComponent, type IconName } from '@hos/shared/ui';
import { WorkOrderTextComponent } from './work-order-text.component';
import { CATEGORY_ICON, placeOf, PRIORITY_TONE } from '@hos/staff/data-access-maintenance';

/** A work order in a list: where, what, how urgent (Urgent/High coloured), status; opens the mobile detail. */
@Component({
  selector: 'hos-work-order-card',
  imports: [TranslocoPipe, IconComponent, RouterLink, WorkOrderTextComponent, AutomationOriginComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block' },
  template: `
    @let o = order();
    <article
      class="flex flex-col gap-3 rounded-hos-md border border-hos-border bg-hos-surface p-4"
      [attr.data-work-order]="o.id"
      [attr.data-status]="o.status"
    >
      <a
        class="flex min-h-(--touch-target-min) items-start gap-3 text-hos-text-primary no-underline hover:underline"
        [routerLink]="['/maintenance/work-orders', o.id]"
      >
        <hos-icon [name]="icon(o.category)" size="md" class="mt-0.5 text-hos-text-secondary" />
        <span class="flex min-w-0 flex-1 flex-col gap-1">
          <span class="flex items-center gap-2">
            <span class="data-text text-hos-lg font-semibold">{{ place(o) }}</span>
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
          </span>
          <hos-work-order-text [order]="o" size="sm" [toggle]="false" />
          @if (o.automation; as origin) {
            <hos-automation-origin [origin]="origin" />
          }
        </span>
        <span class="flex flex-col items-end gap-1 text-hos-xs">
          <span class="status-inline font-medium" [class]="tone(o.priority)">
            @if (o.priority === 'Urgent' || o.priority === 'High') {
              <hos-icon name="priority_high" size="xs" variant="status" />
            }
            {{ 'maintenance.priority.' + o.priority | transloco }}
          </span>
          <span class="text-hos-text-secondary">{{ 'maintenance.status.' + o.status | transloco }}</span>
        </span>
      </a>
      <ng-content />
    </article>
  `,
})
export class WorkOrderCardComponent {
  readonly order = input.required<WorkOrderResponse>();
  protected readonly place = placeOf;
  protected icon(category: string): IconName {
    return CATEGORY_ICON[category] ?? 'handyman';
  }
  protected tone(priority: string): string {
    return PRIORITY_TONE[priority] ?? 'text-hos-text-secondary';
  }
}
