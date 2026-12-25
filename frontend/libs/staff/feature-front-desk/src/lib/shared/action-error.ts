import { problemCode } from '@hos/shared/util';

/** Codes with their own message in `frontDesk.errors`; anything else reads as a general failure. */
const KNOWN = new Set([
  'reservations.no_availability',
  'reservations.arrival_in_the_past',
  'reservations.occupancy_exceeded',
  'reservations.rate_not_available',
  'reservations.rate_plan_not_sellable',
  'reservations.stale_version',
  'reservations.not_confirmed',
  'reservations.room_type_mismatch',
  'reservations.room_out_of_service',
  'reservations.room_already_assigned',
  'reservations.arrival_not_today',
  'reservations.no_room_assigned',
  'reservations.extension_multi_line',
  'reservations.extension_not_later',
  'reservations.same_room',
  'reservations.inventory_busy',
  'frontdesk.room_not_ready',
  'frontdesk.room_out_of_service',
  'frontdesk.room_occupied',
  'frontdesk.already_checked_in',
  'frontdesk.stay_not_in_house',
  'frontdesk.stale_version',
  'frontdesk.night_audit_running',
  'frontdesk.night_audit_too_early',
  'billing.balance_not_zero',
  'billing.reversal_above_limit',
  'billing.already_reversed',
  'billing.late_charge_resolved',
  'auth.permission_denied',
  'request.validation_failed',
  'guest-services.reservation_not_arriving',
]);

/** Translation key of the message for a failed front desk action. */
export function actionErrorKey(error: unknown): string {
  const code = problemCode(error);
  return code && KNOWN.has(code) ? `frontDesk.errors.${code}` : 'frontDesk.errors.general';
}
