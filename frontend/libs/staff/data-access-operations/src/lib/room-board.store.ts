import { computed, effect, inject, untracked } from '@angular/core';
import { Api, getRoomBoard, RoomBoardEntry } from '@hos/shared/api-client';
import { AuthStore, HotelClock } from '@hos/shared/auth';
import { RealtimeConnection } from '@hos/shared/realtime';
import { isoDateIn } from '@hos/shared/util';
import { patchState, signalStore, withComputed, withHooks, withMethods, withState } from '@ngrx/signals';
import {
  attentionItems,
  boardKpis,
  floorsOf,
  housekeepingCounts,
  mergeRooms,
  roomTypesOf,
  PropertyNow,
  sortRooms,
} from './board-model';
import { BusinessDayStore } from './business-day.store';

/** How often the attention list re-checks ETAs against the property clock. */
const CLOCK_TICK_MS = 30_000;

/** Realtime message of the board group (`InsightsMessageTypes.RoomBoardChanged`). */
export const ROOM_BOARD_CHANGED = 'insights.room-board-changed';

/** Permission of the board API and of its realtime group. */
export const BOARD_PERMISSION = 'hk.board.view';

export type LoadStatus = 'idle' | 'loading' | 'ready' | 'error';

interface RoomBoardState {
  readonly status: LoadStatus;
  readonly businessDate: string | null;
  readonly sequence: number;
  readonly rooms: Readonly<Record<string, RoomBoardEntry>>;
  /** Per room, a counter that grows with every live change: the rack highlights the cell when it moves. */
  readonly pulses: Readonly<Record<string, number>>;
  /** Wall clock (epoch ms), ticking every 30 s: overdue arrivals appear without a board change. */
  readonly now: number;
}

const initialState: RoomBoardState = {
  status: 'idle',
  businessDate: null,
  sequence: 0,
  rooms: {},
  pulses: {},
  now: Date.now(),
};

/**
 * Live Room Board (task 2.5): the board of the selected property from `GET /api/insights/room-board`, kept current by
 * `insights.room-board-changed` and reloaded after every reconnect (resync, realtime.md §5). Provided by the shell
 * layout, so Command Center and Room Board share one copy; it loads only for holders of `hk.board.view` and reloads
 * when the session's property changes.
 */
export const RoomBoardStore = signalStore(
  withState(initialState),
  withComputed(({ rooms, businessDate, now }, businessDay = inject(BusinessDayStore)) => {
    const list = computed(() => sortRooms(Object.values(rooms())));
    const propertyNow = computed<PropertyNow | null>(() => {
      const zone = businessDay.timeZoneId();
      if (!zone) {
        return null;
      }
      const time = new Intl.DateTimeFormat('en-GB', {
        hour: '2-digit',
        minute: '2-digit',
        hourCycle: 'h23',
        timeZone: zone,
      });
      return { date: isoDateIn(now(), zone), time: time.format(now()) };
    });
    return {
      propertyNow,
      list,
      floors: computed(() => floorsOf(list())),
      kpis: computed(() => boardKpis(list())),
      housekeeping: computed(() => housekeepingCounts(list())),
      attention: computed(() => attentionItems(list(), businessDate(), propertyNow())),
      roomTypes: computed(() => roomTypesOf(list())),
    };
  }),
  withMethods((store, api = inject(Api)) => {
    let generation = 0;

    return {
      /** Full load; entries newer than the response (a hint that overtook it) are kept. */
      async load(): Promise<void> {
        const current = ++generation;
        patchState(store, { status: store.status() === 'ready' ? 'ready' : 'loading' });
        try {
          const board = await api.invoke(getRoomBoard);
          if (current !== generation) {
            return;
          }
          const fresh = Object.fromEntries(board.rooms.map((room) => [room.roomId, room]));
          const { rooms, changed } = mergeRooms(store.rooms(), board.rooms);
          // Rooms that disappeared from the board (deactivated) are dropped; rooms the load changed pulse as well.
          const kept = Object.fromEntries(Object.entries(rooms).filter(([id]) => id in fresh));
          patchState(store, {
            status: 'ready',
            businessDate: board.businessDate,
            sequence: Math.max(store.sequence(), board.sequence),
            rooms: kept,
            pulses: bump(store.pulses(), store.status() === 'ready' ? changed : []),
          });
        } catch {
          if (current === generation) {
            patchState(store, { status: store.status() === 'ready' ? 'ready' : 'error' });
          }
        }
      },

      /** A live change: newer entries replace older ones per room. */
      apply(entries: readonly RoomBoardEntry[], sequence: number | null): void {
        const { rooms, changed } = mergeRooms(store.rooms(), entries);
        patchState(store, {
          rooms,
          sequence: Math.max(store.sequence(), sequence ?? 0),
          pulses: bump(store.pulses(), changed),
        });
      },

      reset(): void {
        generation++;
        patchState(store, { ...initialState, now: Date.now() });
      },
    };
  }),
  withHooks((store) => {
    const auth = inject(AuthStore);
    const realtime = inject(RealtimeConnection);
    const clock = inject(HotelClock);
    // Property-scoped read models: nothing to load at organisation level (no property selected).
    const allowed = computed(() => auth.currentProperty() !== null && auth.permissionSet().has(BOARD_PERMISSION));
    const subscriptions: (() => void)[] = [];

    return {
      onInit() {
        const ticker = setInterval(() => patchState(store, { now: clock.now() }), CLOCK_TICK_MS);
        subscriptions.push(
          () => clearInterval(ticker),
          realtime.onMessage<{ rooms: RoomBoardEntry[] }>(ROOM_BOARD_CHANGED, (envelope) => {
            if (allowed() && store.status() === 'ready') {
              store.apply(envelope.data.rooms, envelope.sequence);
            }
          }),
          realtime.onReconnected(() => {
            if (allowed()) {
              void store.load();
            }
          }),
        );

        effect(() => {
          auth.contextKey();
          const permitted = allowed();
          untracked(() => {
            store.reset();
            if (permitted) {
              void store.load();
            }
          });
        });
      },
      onDestroy() {
        subscriptions.forEach((unsubscribe) => unsubscribe());
      },
    };
  }),
);

function bump(pulses: Readonly<Record<string, number>>, ids: readonly string[]): Record<string, number> {
  if (ids.length === 0) {
    return pulses as Record<string, number>;
  }
  const next = { ...pulses };
  for (const id of ids) {
    next[id] = (next[id] ?? 0) + 1;
  }
  return next;
}
