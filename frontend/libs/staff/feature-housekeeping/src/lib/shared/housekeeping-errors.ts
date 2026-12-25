import { problemCode } from '@hos/shared/util';

/** Codes with their own message in `housekeeping.errors`; anything else reads as a general failure. */
const KNOWN = new Set([
  'housekeeping.task_already_claimed',
  'housekeeping.not_your_task',
  'housekeeping.task_not_assignable',
  'housekeeping.invalid_task_transition',
  'housekeeping.invalid_cleanliness_transition',
  'housekeeping.not_inspectable',
  'housekeeping.already_inspected',
  'housekeeping.assignee_not_eligible',
  'housekeeping.concurrent_change',
  'housekeeping.room_not_dnd',
]);

export function housekeepingErrorKey(error: unknown): string {
  const code = problemCode(error);
  return code && KNOWN.has(code) ? `housekeeping.errors.${code}` : 'housekeeping.errors.general';
}
