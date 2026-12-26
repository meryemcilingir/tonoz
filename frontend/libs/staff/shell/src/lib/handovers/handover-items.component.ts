import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { OpenItemResponse } from '@hos/shared/api-client';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';
import type { IconName } from '@hos/shared/design-tokens';
import { IconComponent } from '@hos/shared/ui';
import { formatTime } from '@hos/shared/util';
import { BusinessDayStore } from '@hos/staff/data-access-operations';

const KINDS = ['Request', 'Order', 'LateCharge', 'WorkOrder'] as const;

const KIND_ICON: Readonly<Record<string, IconName>> = {
  Request: 'room_service',
  Order: 'restaurant',
  LateCharge: 'receipt_long',
  WorkOrder: 'handyman',
};

/**
 * Open items grouped by kind (task 3.9): guest requests, room-service orders, late charges, work orders — room, what,
 * since when, an amount where there is one; an item finished after the handover says so in words.
 */
@Component({
  selector: 'hos-handover-items',
  imports: [TranslocoPipe, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'flex flex-col gap-4' },
  template: `
    @for (group of groups(); track group.kind) {
      <section class="flex flex-col gap-2" [attr.data-kind]="group.kind">
        <h3 class="m-0 flex items-center gap-2 text-hos-md font-semibold">
          <hos-icon [name]="icon(group.kind)" size="sm" />
          {{ 'handovers.kind.' + group.kind | transloco }}
          <span class="data-text text-hos-sm font-normal text-hos-text-secondary">({{ group.items.length }})</span>
        </h3>
        @if (group.items.length === 0) {
          <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'handovers.nothingOpen' | transloco }}</p>
        } @else {
          <ul class="m-0 flex list-none flex-col gap-1 p-0">
            @for (item of group.items; track item.sourceId) {
              <li
                class="flex flex-wrap items-center gap-x-3 gap-y-1 rounded-hos-sm border border-hos-border px-3 py-2 text-hos-sm"
              >
                <span class="data-text font-semibold">{{ item.roomNumber ?? ('handovers.noRoom' | transloco) }}</span>
                @if (item.detail) {
                  <span>{{ detailKey(item) | transloco }}</span>
                }
                @if (item.amount !== null && item.amount !== undefined) {
                  <span class="data-text">{{ money(item) }}</span>
                }
                <span class="text-hos-xs text-hos-text-secondary">{{
                  'handovers.since' | transloco: { time: time(item.openedAt) }
                }}</span>
                @if (item.closedAt) {
                  <span class="status-inline rounded-hos-sm bg-hos-success-bg px-2 py-0.5 text-hos-xs text-hos-success">
                    <hos-icon name="check_circle" size="xs" variant="status" />{{
                      'handovers.doneSince' | transloco: { time: time(item.closedAt) }
                    }}
                  </span>
                }
              </li>
            }
          </ul>
        }
      </section>
    }
  `,
})
export class HandoverItemsComponent {
  readonly items = input.required<readonly OpenItemResponse[]>();
  private readonly languages = inject(LanguageService);
  private readonly businessDay = inject(BusinessDayStore);
  protected readonly groups = computed(() =>
    KINDS.map((kind) => ({ kind, items: this.items().filter((item) => item.kind === kind) })),
  );

  protected icon(kind: string): IconName {
    return KIND_ICON[kind] ?? 'list';
  }

  /** Request categories, work order priorities and late charge categories have their texts in the staff app already. */
  protected detailKey(item: OpenItemResponse): string {
    switch (item.kind) {
      case 'Request':
        return `guestRequests.category.${item.detail}`;
      case 'WorkOrder':
        return `maintenance.priority.${item.detail}`;
      default:
        return `frontDesk.charge.categories.${item.detail}`;
    }
  }

  protected money(item: OpenItemResponse): string {
    return new Intl.NumberFormat(this.languages.current(), {
      style: 'currency',
      currency: item.currency ?? 'EUR',
    }).format(Number(item.amount));
  }

  protected time(instant: string): string {
    return formatTime(instant, this.languages.current(), this.businessDay.timeZoneId());
  }
}
