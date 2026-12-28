import type { IconName } from '@hos/shared/design-tokens';
import { TimelineEntryResponse } from '@hos/shared/api-client';
import { formatDate, formatMoney } from '@hos/shared/util';

/**
 * Turns an entry's summary arguments (strings from the server: room number, ISO dates, `0.00` amounts, enum names)
 * into display values for the translation `timeline.<module>.<event>` (insights.md §2): dates and money formatted in the
 * user's language, enum values translated (`translate` returns its key when a value is unknown, which then falls back
 * to the raw value). No ids or internal codes reach the text.
 */
export function summaryParams(
  entry: TimelineEntryResponse,
  language: string,
  translate: (key: string) => string,
): Record<string, string> {
  const args = entry.summaryArgs ?? {};
  const params: Record<string, string> = { ...args };

  for (const key of ['arrival', 'departure', 'from', 'to', 'businessDate', 'since']) {
    const value = args[key];
    if (value) {
      params[key] = formatDate(value, language, { year: false });
    }
  }

  if (args['amount'] && args['currency']) {
    params['amount'] = formatMoney(args['amount'], args['currency'], language);
  }

  const enumKey: Record<string, string> = {
    state: entry.type === 'maintenance.room-operational-status-changed' ? 'board.operational' : 'board.cleanliness',
    category:
      entry.module === 'maintenance' ? 'opsTimeline.values.workOrderCategory' : 'opsTimeline.values.chargeCategory',
    method: 'opsTimeline.values.paymentMethod',
    taskType: 'opsTimeline.values.taskType',
    priority: 'opsTimeline.values.priority',
    source: 'opsTimeline.values.source',
    reason: entry.module === 'automation' ? 'opsTimeline.values.loopReason' : 'opsTimeline.values.conflictReason',
    // v0.2 events (task 3.12): the request and room screens' own words for the same values.
    requestCategory: 'guestRequests.category',
    department: 'guestRequests.department',
    channel: entry.module === 'dining' ? 'opsTimeline.values.orderChannel' : 'guestRequests.channel',
    privacy: 'board.privacy',
    status: entry.module === 'automation' ? 'opsTimeline.values.automationStatus' : 'opsTimeline.values.orderStatus',
    // v0.4 (task 5.4a): an automation run's trigger by its name in the builder.
    trigger: 'automations.triggers',
    kind: entry.module === 'concierge' ? 'opsTimeline.values.emergencyKind' : 'opsTimeline.values.lateChargeKind',
    outcome:
      entry.module === 'concierge' ? 'opsTimeline.values.conciergeOutcome' : 'opsTimeline.values.lateChargeOutcome',
    // v0.3 (task 4.6): the concierge's actions and limits in the hotel's words.
    tool: 'opsTimeline.values.conciergeTool',
    limit: 'opsTimeline.values.conciergeLimit',
  };
  for (const [key, prefix] of Object.entries(enumKey)) {
    const value = args[key];
    if (value) {
      const translationKey = `${prefix}.${value}`;
      const translated = translate(translationKey);
      const text = translated && translated !== translationKey ? translated : value;
      // State names are capitalised labels elsewhere; inside a sentence they read in lower case.
      params[key] = key === 'state' || key === 'privacy' ? text.toLocaleLowerCase(language) : text;
    }
  }

  return params;
}

/** Variant of the summary key for arguments that change the sentence (early check-out, walk-in, above limit). */
export function summaryKey(entry: TimelineEntryResponse): string {
  const args = entry.summaryArgs ?? {};
  if (entry.type === 'frontdesk.stay-checked-out' && args['early'] === 'true') {
    return `${entry.summaryKey}-early`;
  }
  if (entry.type === 'frontdesk.stay-checked-in' && args['walkIn'] === 'true') {
    return `${entry.summaryKey}-walk-in`;
  }
  if (entry.type === 'maintenance.room-operational-status-changed' && args['to']) {
    return `${entry.summaryKey}-until`;
  }
  if (entry.type === 'guestservices.service-request-completed' && args['withinSla'] === 'false') {
    return `${entry.summaryKey}-late`;
  }
  let key = entry.summaryKey;
  if (entry.type === 'dining.order-cancelled' && args['unbilledLoss'] === 'true') {
    key = `${key}-loss`;
  }
  // Requests for an arriving guest (early check-in) and orders or late charges whose room is gone have no room.
  return NO_ROOM_VARIANTS.has(entry.type) && !args['room'] ? `${key}-no-room` : key;
}

const NO_ROOM_VARIANTS = new Set([
  'billing.late-charge-recorded',
  'guestservices.service-request-created',
  'guestservices.service-request-routed',
  'guestservices.request-escalated',
  'dining.order-placed',
  'dining.order-delivered',
  'dining.order-cancelled',
  'concierge.tool-executed',
  'concierge.tool-rejected',
  'concierge.limit-reached',
  'concierge.emergency-reported',
  'concierge.order-approval-requested',
  'guestservices.recovery-case-opened',
  'guestservices.recovery-case-resolved',
  'automation.rule-executed',
  'automation.loop-prevented',
]);

const ICONS: Readonly<Record<string, IconName>> = {
  'reservations.reservation-created': 'mobile_ticket',
  'reservations.reservation-modified': 'edit_calendar',
  'reservations.reservation-cancelled': 'event_busy',
  'reservations.reservation-no-show': 'person_off',
  'reservations.room-assigned': 'key',
  'reservations.inventory-conflict-detected': 'warning',
  'frontdesk.stay-checked-in': 'login',
  'frontdesk.stay-checked-out': 'logout',
  'frontdesk.stay-extended': 'date_range',
  'frontdesk.stay-room-moved': 'swap_horiz',
  'frontdesk.night-audit-completed': 'fact_check',
  'frontdesk.business-date-advanced': 'today',
  'billing.charge-posted': 'receipt_long',
  'billing.payment-recorded': 'payments',
  'billing.entry-reversed': 'undo',
  'housekeeping.cleaning-task-created': 'cleaning_services',
  'housekeeping.cleaning-task-assigned': 'assignment_ind',
  'housekeeping.cleaning-task-completed': 'check',
  'maintenance.work-order-created': 'handyman',
  'maintenance.work-order-completed': 'build',
  'billing.late-charge-recorded': 'receipt_long',
  'billing.late-charge-resolved': 'task_alt',
  'housekeeping.cleaning-task-deferred': 'schedule',
  'guestservices.service-request-created': 'room_service',
  'guestservices.service-request-routed': 'alt_route',
  'guestservices.service-request-completed': 'task_alt',
  'guestservices.service-request-reopened': 'replay',
  'guestservices.service-request-cancelled': 'cancel',
  'guestservices.sla-breached': 'timer_off',
  'guestservices.request-escalated': 'priority_high',
  'guestservices.room-privacy-changed': 'do_not_disturb_on',
  'guestservices.welfare-check-due': 'health_and_safety',
  'guestservices.recovery-case-opened': 'crisis_alert',
  'guestservices.recovery-case-resolved': 'task_alt',
  'dining.order-placed': 'restaurant_menu',
  'dining.order-status-changed': 'skillet',
  'dining.order-delivered': 'room_service',
  'dining.order-cancelled': 'cancel',
  'dining.stock-low': 'inventory_2',
  'concierge.tool-executed': 'smart_toy',
  'concierge.tool-rejected': 'block',
  'concierge.limit-reached': 'speed',
  'concierge.emergency-reported': 'emergency_home',
  'concierge.order-approval-requested': 'pending_actions',
  'automation.rule-executed': 'bolt',
  'automation.loop-prevented': 'block',
};

const STATE_ICONS: Readonly<Record<string, IconName>> = {
  Dirty: 'cleaning_services',
  Cleaning: 'autorenew',
  Clean: 'check',
  Inspected: 'verified',
  OutOfOrder: 'block',
  OutOfService: 'build',
  InService: 'check_circle',
};

export function entryIcon(entry: TimelineEntryResponse): IconName {
  const state = entry.summaryArgs?.['state'];
  if (state && STATE_ICONS[state]) {
    return STATE_ICONS[state];
  }
  return ICONS[entry.type] ?? 'circle';
}

/** Entries that need attention are shown with a filled icon in the danger colour. */
export function isCritical(entry: TimelineEntryResponse): boolean {
  return (
    entry.type === 'reservations.inventory-conflict-detected' ||
    entry.type === 'guestservices.sla-breached' ||
    entry.type === 'guestservices.request-escalated' ||
    entry.type === 'guestservices.welfare-check-due' ||
    entry.type === 'concierge.emergency-reported' ||
    entry.type === 'guestservices.recovery-case-opened' ||
    entry.type === 'automation.loop-prevented' ||
    (entry.type === 'maintenance.room-operational-status-changed' && entry.summaryArgs?.['state'] === 'OutOfOrder')
  );
}
