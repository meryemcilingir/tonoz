import type { IconName } from '@hos/shared/design-tokens';
import { OperationalPeriodResponse, RoomConflictResponse, WorkOrderResponse } from '@hos/shared/api-client';

/** Permissions of the maintenance pages (security-and-authorization.md §4). */
export const WO_CREATE = 'workorders.create';
export const WO_EXECUTE = 'workorders.execute';
export const WO_ASSIGN = 'workorders.assign';
/** Owner, 2026-12-26: delete a work order photo with a reason (GM, MTS). */
export const WO_DELETE_PHOTOS = 'workorders.photos.delete';
export const ROOMS_SET_OOO = 'rooms.set-ooo';

/** Realtime hint of the maintenance department group (`MaintenanceMessageTypes.WorkOrdersChanged`). */
export const WORK_ORDERS_CHANGED = 'maintenance.work-orders-changed';

export const RELOAD_DEBOUNCE_MS = 300;

export type LoadStatus = 'idle' | 'loading' | 'ready' | 'error';

export const PRIORITY_ORDER = ['Urgent', 'High', 'Normal', 'Low'] as const;

/** Urgent and High carry colour (they need someone now); Normal and Low stay neutral. */
export const PRIORITY_TONE: Readonly<Record<string, string>> = {
  Urgent: 'text-hos-danger',
  High: 'text-hos-warning',
  Normal: 'text-hos-text-secondary',
  Low: 'text-hos-text-muted',
};

export const CATEGORY_ICON: Readonly<Record<string, IconName>> = {
  Hvac: 'mode_fan',
  Plumbing: 'plumbing',
  Electrical: 'bolt',
  Furniture: 'chair',
  Other: 'handyman',
};

/** Where a work order is: room number or the free-text location. */
export function placeOf(order: Pick<WorkOrderResponse, 'roomNumber' | 'location'>): string {
  return order.roomNumber ?? order.location ?? '';
}

/** A period with the reservations it blocks (M2) — the out-of-order screen's rows. */
export interface BlockRow {
  readonly period: OperationalPeriodResponse;
  readonly conflicts: readonly RoomConflictResponse[];
}

/** Periods in date order with their conflicts; periods that need a decision first (work done, long out of service). */
export function blockRows(
  periods: readonly OperationalPeriodResponse[],
  conflicts: readonly RoomConflictResponse[],
): BlockRow[] {
  const attention = (period: OperationalPeriodResponse) =>
    period.workOrderCompleted || period.prolonged ? 0 : conflicts.some((c) => c.periodId === period.id) ? 1 : 2;
  return [...periods]
    .sort((a, b) => attention(a) - attention(b) || a.from.localeCompare(b.from))
    .map((period) => ({ period, conflicts: conflicts.filter((conflict) => conflict.periodId === period.id) }));
}
