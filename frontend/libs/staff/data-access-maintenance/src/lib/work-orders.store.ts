import { computed, effect, inject, untracked } from '@angular/core';
import {
  Api,
  addWorkOrderPhoto$Jpeg,
  addWorkOrderPhoto$Png,
  addWorkOrderPhoto$Webp,
  assignWorkOrder,
  completeWorkOrder,
  CreateWorkOrder,
  createWorkOrder,
  listMyWorkOrders,
  listWorkOrderAssignees,
  listWorkOrders,
  startWorkOrder,
  WorkOrderAssigneeResponse,
  WorkOrderPhotoResponse,
  WorkOrderResponse,
} from '@hos/shared/api-client';
import { AuthStore, idempotent } from '@hos/shared/auth';
import { RealtimeConnection } from '@hos/shared/realtime';
import { patchState, signalStore, withComputed, withHooks, withMethods, withState } from '@ngrx/signals';
import { LoadStatus, RELOAD_DEBOUNCE_MS, WO_ASSIGN, WO_EXECUTE, WORK_ORDERS_CHANGED } from './maintenance-model';

interface WorkOrdersState {
  readonly status: LoadStatus;
  readonly mine: readonly WorkOrderResponse[];
  /** All open work orders (supervisors, `workorders.assign`). */
  readonly all: readonly WorkOrderResponse[];
  readonly assignees: readonly WorkOrderAssigneeResponse[];
  readonly busyId: string | null;
}

const initialState: WorkOrdersState = { status: 'idle', mine: [], all: [], assignees: [], busyId: null };

/**
 * Work orders (task 2.4): the technician's own, and for supervisors every open one with the technicians to assign
 * (the server checks the assignee). Live through the maintenance department hint. Provided by the page.
 */
export const WorkOrdersStore = signalStore(
  withState(initialState),
  withComputed((store, auth = inject(AuthStore)) => ({
    canExecute: computed(() => auth.permissionSet().has(WO_EXECUTE)),
    canAssign: computed(() => auth.permissionSet().has(WO_ASSIGN)),
    assigneeNames: computed(
      () => new Map(store.assignees().map((assignee) => [assignee.id, assignee.displayName] as const)),
    ),
  })),
  withMethods((store, api = inject(Api)) => {
    let generation = 0;
    const load = async (): Promise<void> => {
      const current = ++generation;
      patchState(store, { status: store.status() === 'ready' ? 'ready' : 'loading' });
      try {
        const [mine, all, assignees] = await Promise.all([
          store.canExecute() ? api.invoke(listMyWorkOrders) : Promise.resolve([]),
          store.canAssign() ? api.invoke(listWorkOrders) : Promise.resolve([]),
          store.canAssign() ? api.invoke(listWorkOrderAssignees) : Promise.resolve([]),
        ]);
        if (current === generation) {
          patchState(store, { status: 'ready', mine, all, assignees });
        }
      } catch {
        if (current === generation) {
          patchState(store, { status: store.status() === 'ready' ? 'ready' : 'error' });
        }
      }
    };
    const run = async (id: string, call: () => Promise<unknown>): Promise<void> => {
      patchState(store, { busyId: id });
      try {
        await call();
      } finally {
        patchState(store, { busyId: null });
        await load();
      }
    };
    return {
      load,
      start: (id: string) => run(id, () => api.invoke(startWorkOrder, { id })),
      complete: (id: string) => run(id, () => api.invoke(completeWorkOrder, { id })),
      assign: (id: string, assigneeId: string) =>
        run(id, () => api.invoke(assignWorkOrder, { id, body: { assigneeId } })),
      /** Reports a problem; `key` is the user action's Idempotency-Key. */
      async create(body: CreateWorkOrder, key: string): Promise<WorkOrderResponse> {
        const created = await api.invoke(createWorkOrder, { body }, idempotent(key));
        await load();
        return created;
      },
      /** Adds a photo (task 3.10); the server checks and re-encodes it, the type only picks the request's media type. */
      addPhoto(id: string, photo: Blob): Promise<WorkOrderPhotoResponse> {
        return uploadPhoto(api, id, photo);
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
    const allowed = computed(() => auth.currentProperty() !== null && (store.canExecute() || store.canAssign()));
    const subscriptions: (() => void)[] = [];
    let timer: ReturnType<typeof setTimeout> | undefined;
    const reloadSoon = () => {
      clearTimeout(timer);
      timer = setTimeout(() => allowed() && void store.load(), RELOAD_DEBOUNCE_MS);
    };
    return {
      onInit() {
        subscriptions.push(realtime.onMessage(WORK_ORDERS_CHANGED, reloadSoon), realtime.onReconnected(reloadSoon));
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

/**
 * Uploads a work order photo as the raw request body (task 3.10, ADR-0029). The server trusts neither the name nor the
 * type — it reads the bytes — but it accepts only these three media types, so anything else is sent as JPEG and refused
 * there with its own message if it is not one.
 */
export function uploadPhoto(api: Api, id: string, photo: Blob): Promise<WorkOrderPhotoResponse> {
  switch (photo.type) {
    case 'image/png':
      return api.invoke(addWorkOrderPhoto$Png, { id, body: photo });
    case 'image/webp':
      return api.invoke(addWorkOrderPhoto$Webp, { id, body: photo });
    default:
      return api.invoke(addWorkOrderPhoto$Jpeg, { id, body: photo });
  }
}
