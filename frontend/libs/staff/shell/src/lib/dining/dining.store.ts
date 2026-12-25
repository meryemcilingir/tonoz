import { computed, effect, inject, untracked } from '@angular/core';
import {
  acceptDiningOrder,
  Api,
  cancelDiningOrder,
  completeKitchenTicket,
  deliverDiningOrder,
  listDiningOrders,
  OrderResponse,
  pickUpDiningOrder,
  rejectDiningOrder,
  startKitchenTicket,
} from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { RealtimeConnection } from '@hos/shared/realtime';
import { patchState, signalStore, withComputed, withHooks, withMethods, withState } from '@ngrx/signals';

/** Permissions of the kitchen display and the runner list (security-and-authorization.md §4, note 8). */
export const ORDERS_VIEW = 'orders.view';
export const ORDERS_PREPARE = 'orders.prepare';
export const ORDERS_DELIVER = 'orders.deliver';

/** Realtime hint of the dining group (`DiningMessageTypes.OrdersChanged`). */
export const ORDERS_CHANGED = 'dining.orders-changed';

const RELOAD_DEBOUNCE_MS = 250;

export type OrderAction = 'accept' | 'reject' | 'cancel' | 'pickUp' | 'deliver';
export type TicketAction = 'start' | 'ready';

type LoadStatus = 'idle' | 'loading' | 'ready' | 'error';

interface DiningState {
  readonly status: LoadStatus;
  readonly orders: readonly OrderResponse[];
  readonly busyId: string | null;
}

const initialState: DiningState = { status: 'idle', orders: [], busyId: null };

/**
 * The property's open room-service orders (task 3.4), oldest first, for the kitchen display and the runner list. Live:
 * the dining group's hint reloads them, as does every reconnect. Provided by each page.
 */
export const DiningOrdersStore = signalStore(
  withState(initialState),
  withComputed((store) => ({
    placed: computed(() => store.orders().filter((order) => order.status === 'Placed')),
    ready: computed(() => store.orders().filter((order) => order.status === 'Ready')),
    onTheWay: computed(() => store.orders().filter((order) => order.status === 'PickedUp')),
  })),
  withMethods((store, api = inject(Api)) => {
    let generation = 0;
    const load = async (): Promise<void> => {
      const current = ++generation;
      patchState(store, { status: store.status() === 'ready' ? 'ready' : 'loading' });
      try {
        const orders = await api.invoke(listDiningOrders, { open: true });
        if (current === generation) {
          patchState(store, { status: 'ready', orders });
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
      /** Runs an order step and reloads; rethrows so the page can explain a refusal. */
      act(action: OrderAction, id: string): Promise<void> {
        const call = {
          accept: acceptDiningOrder,
          reject: rejectDiningOrder,
          cancel: cancelDiningOrder,
          pickUp: pickUpDiningOrder,
          deliver: deliverDiningOrder,
        }[action];
        return run(id, () => api.invoke(call, { id }));
      },
      ticket(action: TicketAction, ticketId: string): Promise<void> {
        return run(ticketId, () =>
          api.invoke(action === 'start' ? startKitchenTicket : completeKitchenTicket, { id: ticketId }),
        );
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
    const allowed = computed(() => auth.currentProperty() !== null && auth.permissionSet().has(ORDERS_VIEW));
    const subscriptions: (() => void)[] = [];
    let timer: ReturnType<typeof setTimeout> | undefined;
    const reloadSoon = () => {
      clearTimeout(timer);
      timer = setTimeout(() => allowed() && void store.load(), RELOAD_DEBOUNCE_MS);
    };
    return {
      onInit() {
        subscriptions.push(realtime.onMessage(ORDERS_CHANGED, reloadSoon), realtime.onReconnected(reloadSoon));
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

/** Minutes since an instant (for the ticket timers), never negative. */
export function minutesSince(instant: string, now: number): number {
  return Math.max(0, Math.floor((now - Date.parse(instant)) / 60_000));
}
