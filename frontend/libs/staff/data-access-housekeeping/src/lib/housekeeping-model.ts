import { CleaningTaskResponse } from '@hos/shared/api-client';

/** Permissions of the housekeeping pages (security-and-authorization.md §4). */
export const HK_EXECUTE = 'hk.tasks.execute';
export const HK_ASSIGN = 'hk.tasks.assign';
export const HK_INSPECT = 'hk.tasks.inspect';

/** Realtime hint of the housekeeping department group (`HousekeepingMessageTypes.TasksChanged`). */
export const TASKS_CHANGED = 'housekeeping.tasks-changed';

/** Several hints in a row (a check-out creates a task and dirties the room) are loaded once. */
export const RELOAD_DEBOUNCE_MS = 300;

export type LoadStatus = 'idle' | 'loading' | 'ready' | 'error';

/** `HH:mm` of an API time (`HH:mm:ss`), null when absent. */
export function hhmm(time: string | null | undefined): string | null {
  return time ? time.slice(0, 5) : null;
}

/**
 * A housekeeper's list (H5 v0.1, the server's order): their own tasks first — the one in progress on top —, then the
 * open tasks they may claim, then the ones waiting because the guest asked not to be disturbed (H4, task 3.3). Within
 * each group the server's priority order (arrival with the earliest ETA first) stays.
 */
export function myTaskGroups(tasks: readonly CleaningTaskResponse[], me: string | null) {
  const mine = tasks.filter((task) => task.assigneeId !== null && task.assigneeId === me);
  return {
    current: mine.filter((task) => task.status === 'InProgress'),
    assigned: mine.filter((task) => task.status === 'Assigned'),
    claimable: tasks.filter((task) => task.assigneeId === null && task.status === 'Open'),
    waiting: tasks.filter((task) => task.status === 'Deferred' && (task.assigneeId === null || task.assigneeId === me)),
  };
}

/** The room's guest asked not to be disturbed (privacy dimension, task 3.3). */
export function isDoNotDisturb(task: CleaningTaskResponse): boolean {
  return task.privacy === 'DoNotDisturb';
}

/** The supervisor's columns: to assign, assigned or in progress, and done but awaiting inspection. */
export function supervisorGroups(tasks: readonly CleaningTaskResponse[]) {
  return {
    open: tasks.filter((task) => task.status === 'Open'),
    active: tasks.filter(
      (task) => task.status === 'Assigned' || task.status === 'InProgress' || task.status === 'Deferred',
    ),
    inspection: tasks.filter((task) => task.status === 'Completed' && task.awaitingInspection),
  };
}
