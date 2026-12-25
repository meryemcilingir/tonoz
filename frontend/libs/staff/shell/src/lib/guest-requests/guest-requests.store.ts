import { computed, effect, inject, untracked } from '@angular/core';
import {
  Api,
  cancelServiceRequest,
  completeServiceRequest,
  createServiceRequest,
  CreateServiceRequestBody,
  listServiceRequests,
  reopenServiceRequest,
  ServiceRequestResponse,
  startServiceRequest,
} from '@hos/shared/api-client';
import { AuthStore, idempotent } from '@hos/shared/auth';
import { RealtimeConnection } from '@hos/shared/realtime';
import { patchState, signalStore, withComputed, withHooks, withMethods, withState } from '@ngrx/signals';

/** Permissions of the guest requests queue (security-and-authorization.md §4). */
export const REQUESTS_MANAGE = 'requests.manage';
export const REQUESTS_CREATE = 'requests.create';

/** Realtime hint of the guest services group (`GuestServicesMessageTypes.RequestsChanged`). */
export const REQUESTS_CHANGED = 'guest-services.requests-changed';

/** Several hints in a row (a request is created and routed) are loaded once. */
const RELOAD_DEBOUNCE_MS = 300;

export type RequestAction = 'start' | 'complete' | 'cancel' | 'reopen';

type LoadStatus = 'idle' | 'loading' | 'ready' | 'error';

interface GuestRequestsState {
  readonly status: LoadStatus;
  readonly requests: readonly ServiceRequestResponse[];
  readonly busyId: string | null;
}

const initialState: GuestRequestsState = { status: 'idle', requests: [], busyId: null };

export function isActive(request: ServiceRequestResponse): boolean {
  return request.status === 'Open' || request.status === 'Routed' || request.status === 'InProgress';
}

/**
 * The guest requests queue (task 3.3): every active request of the property, most urgent first (escalated, breached,
 * due soonest — the server's order), then those finished in the last 24 hours. Live: the server's hint for the guest
 * services group reloads it, as does every reconnect. Provided by the page.
 */
export const GuestRequestsStore = signalStore(
  withState(initialState),
  withComputed((store) => ({
    active: computed(() => store.requests().filter(isActive)),
    finished: computed(() => store.requests().filter((request) => !isActive(request))),
  })),
  withMethods((store, api = inject(Api)) => {
    let generation = 0;
    const load = async (): Promise<void> => {
      const current = ++generation;
      patchState(store, { status: store.status() === 'ready' ? 'ready' : 'loading' });
      try {
        const requests = await api.invoke(listServiceRequests);
        if (current === generation) {
          patchState(store, { status: 'ready', requests });
        }
      } catch {
        if (current === generation) {
          patchState(store, { status: store.status() === 'ready' ? 'ready' : 'error' });
        }
      }
    };
    return {
      load,
      /** Runs the step and reloads; rethrows so the page can explain a refusal. */
      async act(action: RequestAction, id: string): Promise<void> {
        patchState(store, { busyId: id });
        try {
          const call =
            action === 'start'
              ? startServiceRequest
              : action === 'complete'
                ? completeServiceRequest
                : action === 'cancel'
                  ? cancelServiceRequest
                  : reopenServiceRequest;
          await api.invoke(call, { id });
        } finally {
          patchState(store, { busyId: null });
          await load();
        }
      },
      /** A request entered by staff; `key` is the user action's Idempotency-Key. */
      async create(body: CreateServiceRequestBody, key: string): Promise<ServiceRequestResponse> {
        const created = await api.invoke(createServiceRequest, { body }, idempotent(key));
        await load();
        return created;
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
    const allowed = computed(() => auth.currentProperty() !== null && auth.permissionSet().has(REQUESTS_MANAGE));
    const subscriptions: (() => void)[] = [];
    let timer: ReturnType<typeof setTimeout> | undefined;
    const reloadSoon = () => {
      clearTimeout(timer);
      timer = setTimeout(() => allowed() && void store.load(), RELOAD_DEBOUNCE_MS);
    };
    return {
      onInit() {
        subscriptions.push(realtime.onMessage(REQUESTS_CHANGED, reloadSoon), realtime.onReconnected(reloadSoon));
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
