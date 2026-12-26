import { problemCode } from '@hos/shared/util';

/** Codes with their own message in `maintenance.errors`; anything else reads as a general failure. */
const KNOWN = new Set([
  'maintenance.not_your_work_order',
  'maintenance.work_order_not_assignable',
  'maintenance.invalid_work_order_transition',
  'maintenance.assignee_not_eligible',
  'maintenance.period_overlaps',
  'maintenance.period_in_past',
  'maintenance.already_returned',
  'maintenance.room_not_found',
  'maintenance.concurrent_change',
  'maintenance.too_many_photos',
  'maintenance.photo_not_found',
  'storage.not_an_image',
  'storage.image_too_large',
  'request.validation_failed',
]);

export function maintenanceErrorKey(error: unknown): string {
  const code = problemCode(error);
  return code && KNOWN.has(code) ? `maintenance.errors.${code}` : 'maintenance.errors.general';
}
