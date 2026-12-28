import { computed, effect, inject, untracked } from '@angular/core';
import { Api, getTimeline, TimelineEntryResponse } from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { RealtimeConnection } from '@hos/shared/realtime';
import { isoDateIn } from '@hos/shared/util';
import { patchState, signalStore, withHooks, withMethods, withState } from '@ngrx/signals';
import { BusinessDayStore } from './business-day.store';
import { LoadStatus } from './room-board.store';
import {
  EMPTY_TIMELINE_FILTER,
  matchesTimelineFilter,
  mergeTimeline,
  TIMELINE_KEEP,
  TimelineFilter,
} from './timeline-model';

/** Realtime message of the property group (`InsightsMessageTypes.TimelineEntryAdded`). */
export const TIMELINE_ENTRY_ADDED = 'insights.timeline-entry-added';

export const TIMELINE_PERMISSION = 'timeline.view';

/** Page size of the first load, of every catch-up and of every older page (the API's maximum). */
const PAGE = 200;

/** How many entries the list may hold once older pages were loaded (90 days of a busy hotel stay out of reach). */
const KEEP_WITH_OLDER = 2000;

interface TimelineState {
  readonly status: LoadStatus;
  /** Newest first. */
  readonly entries: readonly TimelineEntryResponse[];
  /** The highest sequence received: the catch-up cursor (`afterSequence`). */
  readonly latestSequence: number;
  /** Sequences that arrived live (the list highlights them once). */
  readonly fresh: readonly number[];
  /** The server's filters of the list (task 5.4a). */
  readonly filter: TimelineFilter;
  /** Older entries exist with these filters (`beforeSequence` pages). */
  readonly hasOlder: boolean;
  readonly loadingOlder: boolean;
  readonly olderFailed: boolean;
}

const initialState: TimelineState = {
  status: 'idle',
  entries: [],
  latestSequence: 0,
  fresh: [],
  filter: EMPTY_TIMELINE_FILTER,
  hasOlder: false,
  loadingOlder: false,
  olderFailed: false,
};

/** The filter as query parameters of `GET /api/insights/timeline`. */
function filterParams(filter: TimelineFilter): { module?: string; actor?: string; room?: string; date?: string } {
  const room = filter.room.trim();
  return {
    ...(filter.module ? { module: filter.module } : {}),
    ...(filter.actor ? { actor: filter.actor } : {}),
    ...(room ? { room } : {}),
    ...(filter.date ? { date: filter.date } : {}),
  };
}

/**
 * Ops Timeline (tasks 2.6, 5.4a): the latest entries from `GET /api/insights/timeline` with the server's filters (area,
 * actor, room, a day), older pages with `beforeSequence` through the 90 days kept, live entries from
 * `insights.timeline-entry-added` when they match, and an incremental catch-up with `afterSequence` after a reconnect or
 * a gap in the live sequence (realtime.md §5); `resetRequired` replaces the list. Loads only for holders of `timeline.view`.
 */
export const TimelineStore = signalStore(
  withState(initialState),
  withMethods((store, api = inject(Api), businessDay = inject(BusinessDayStore)) => {
    let generation = 0;
    // Older pages raise the limit; the live list alone keeps the usual number.
    const keep = (): number => (store.entries().length > TIMELINE_KEEP ? KEEP_WITH_OLDER : TIMELINE_KEEP);

    const load = async (): Promise<void> => {
      const current = ++generation;
      patchState(store, { status: 'loading', hasOlder: false, olderFailed: false });
      try {
        const page = await api.invoke(getTimeline, { limit: PAGE, ...filterParams(store.filter()) });
        if (current === generation) {
          patchState(store, {
            status: 'ready',
            entries: mergeTimeline([], page.entries),
            latestSequence: page.latestSequence,
            hasOlder: page.hasOlder ?? false,
          });
        }
      } catch {
        if (current === generation) {
          patchState(store, { status: 'error' });
        }
      }
    };

    /** Fetches what came after the last received entry; falls back to a full load when the server says so. */
    const catchUp = async (): Promise<void> => {
      if (store.status() !== 'ready') {
        return load();
      }
      const current = generation;
      try {
        const page = await api.invoke(getTimeline, {
          afterSequence: store.latestSequence(),
          limit: PAGE,
          ...filterParams(store.filter()),
        });
        if (current !== generation) {
          return;
        }
        if (page.resetRequired) {
          patchState(store, {
            entries: mergeTimeline([], page.entries),
            latestSequence: page.latestSequence,
            hasOlder: page.hasOlder ?? false,
          });
          return;
        }
        patchState(store, {
          entries: mergeTimeline(store.entries(), page.entries, keep()),
          latestSequence: Math.max(store.latestSequence(), page.latestSequence),
          fresh: page.entries.map((entry) => entry.sequence),
        });
      } catch {
        // The next reconnect or live gap retries.
      }
    };

    return {
      load,
      catchUp,

      /** Replaces the server's filters and reloads the latest matching entries. */
      setFilter(filter: TimelineFilter): void {
        patchState(store, { filter, entries: [], fresh: [] });
        void load();
      },

      /** The page before the oldest entry shown, with the same filters. */
      async loadOlder(): Promise<void> {
        const oldest = store.entries().at(-1);
        if (!oldest || store.loadingOlder()) {
          return;
        }
        const current = generation;
        patchState(store, { loadingOlder: true, olderFailed: false });
        try {
          const page = await api.invoke(getTimeline, {
            beforeSequence: oldest.sequence,
            limit: PAGE,
            ...filterParams(store.filter()),
          });
          if (current === generation) {
            patchState(store, {
              entries: mergeTimeline(store.entries(), page.entries, KEEP_WITH_OLDER),
              hasOlder: page.hasOlder ?? false,
              loadingOlder: false,
            });
          }
        } catch {
          if (current === generation) {
            patchState(store, { loadingOlder: false, olderFailed: true });
          }
        }
      },

      /** A live entry; a gap in the sequence (a missed message) triggers a catch-up. Entries outside the filters only move the cursor. */
      receive(entry: TimelineEntryResponse): void {
        const gap = entry.sequence > store.latestSequence() + 1;
        const today = store.filter().date ? isoDateIn(entry.occurredAt, businessDay.timeZoneId()) : undefined;
        const matches = matchesTimelineFilter(entry, store.filter(), today);
        patchState(store, {
          entries: matches ? mergeTimeline(store.entries(), [entry], keep()) : store.entries(),
          latestSequence: gap ? store.latestSequence() : Math.max(store.latestSequence(), entry.sequence),
          fresh: matches ? [entry.sequence] : store.fresh(),
        });
        if (gap) {
          void catchUp();
        }
      },

      reset(): void {
        generation++;
        patchState(store, { ...initialState, filter: store.filter() });
      },
    };
  }),
  withHooks((store) => {
    const auth = inject(AuthStore);
    const realtime = inject(RealtimeConnection);
    // Property-scoped read models: nothing to load at organisation level (no property selected).
    const allowed = computed(() => auth.currentProperty() !== null && auth.permissionSet().has(TIMELINE_PERMISSION));
    const subscriptions: (() => void)[] = [];

    return {
      onInit() {
        subscriptions.push(
          realtime.onMessage<TimelineEntryResponse>(TIMELINE_ENTRY_ADDED, (envelope) => {
            if (allowed() && store.status() === 'ready') {
              store.receive(envelope.data);
            }
          }),
          realtime.onReconnected(() => {
            if (allowed()) {
              void store.catchUp();
            }
          }),
        );

        effect(() => {
          auth.contextKey();
          const permitted = allowed();
          untracked(() => {
            store.reset();
            patchState(store, { filter: EMPTY_TIMELINE_FILTER });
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
