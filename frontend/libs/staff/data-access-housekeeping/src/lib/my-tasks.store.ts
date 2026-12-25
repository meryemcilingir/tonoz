import { computed, effect, inject, untracked } from '@angular/core';
import {
  Api,
  CleaningTaskResponse,
  claimCleaningTask,
  completeCleaningTask,
  leaveCleaningTaskForLater,
  listMyCleaningTasks,
  startCleaningTask,
} from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { RealtimeConnection } from '@hos/shared/realtime';
import { patchState, signalStore, withComputed, withHooks, withMethods, withState } from '@ngrx/signals';
import { HK_EXECUTE, LoadStatus, myTaskGroups, RELOAD_DEBOUNCE_MS, TASKS_CHANGED } from './housekeeping-model';

/** `leave`: "Leave and come back later" — only for a started task in a room on Do Not Disturb (task 3.3). */
export type TaskAction = 'claim' | 'start' | 'complete' | 'leave';

interface MyTasksState {
  readonly status: LoadStatus;
  readonly tasks: readonly CleaningTaskResponse[];
  /** The task whose action is running (its buttons are disabled). */
  readonly busyId: string | null;
}

const initialState: MyTasksState = { status: 'idle', tasks: [], busyId: null };

/**
 * The housekeeper's "My tasks" (task 2.2): own tasks and the open ones to claim, in the server's priority order (arrival
 * today with the earliest ETA first, H5 v0.1). Reloads on the department hint (a check-out creates a departure task, a
 * supervisor assigns one) and after a reconnect. Provided by the page.
 */
export const MyTasksStore = signalStore(
  withState(initialState),
  withComputed((store, auth = inject(AuthStore)) => ({
    groups: computed(() => myTaskGroups(store.tasks(), auth.user()?.id ?? null)),
  })),
  withMethods((store, api = inject(Api)) => {
    let generation = 0;
    const load = async (): Promise<void> => {
      const current = ++generation;
      patchState(store, { status: store.status() === 'ready' ? 'ready' : 'loading' });
      try {
        const tasks = await api.invoke(listMyCleaningTasks);
        if (current === generation) {
          patchState(store, { status: 'ready', tasks });
        }
      } catch {
        if (current === generation) {
          patchState(store, { status: store.status() === 'ready' ? 'ready' : 'error' });
        }
      }
    };
    return {
      load,
      /** Runs the step and reloads; rethrows so the page can explain a refusal (e.g. someone claimed it first). */
      async act(action: TaskAction, taskId: string): Promise<void> {
        patchState(store, { busyId: taskId });
        try {
          const call =
            action === 'claim'
              ? claimCleaningTask
              : action === 'start'
                ? startCleaningTask
                : action === 'leave'
                  ? leaveCleaningTaskForLater
                  : completeCleaningTask;
          await api.invoke(call, { id: taskId });
        } finally {
          patchState(store, { busyId: null });
          await load();
        }
      },
      reset(): void {
        generation++;
        patchState(store, initialState);
      },
    };
  }),
  withHooks((store) => {
    const auth = inject(AuthStore);
    const realtime = inject(RealtimeConnection);
    const allowed = computed(() => auth.currentProperty() !== null && auth.permissionSet().has(HK_EXECUTE));
    const subscriptions: (() => void)[] = [];
    let timer: ReturnType<typeof setTimeout> | undefined;
    const reloadSoon = () => {
      clearTimeout(timer);
      timer = setTimeout(() => allowed() && void store.load(), RELOAD_DEBOUNCE_MS);
    };
    return {
      onInit() {
        subscriptions.push(realtime.onMessage(TASKS_CHANGED, reloadSoon), realtime.onReconnected(reloadSoon));
        effect(() => {
          auth.contextKey();
          const permitted = allowed();
          untracked(() => (permitted ? void store.load() : store.reset()));
        });
      },
      onDestroy() {
        clearTimeout(timer);
        subscriptions.forEach((unsubscribe) => unsubscribe());
      },
    };
  }),
);
