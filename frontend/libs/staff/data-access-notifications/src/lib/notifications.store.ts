import type { IconName } from '@hos/shared/design-tokens';
import { computed, effect, inject, untracked } from '@angular/core';
import {
  Api,
  listMyNotifications,
  markAllNotificationsRead,
  markNotificationRead,
  NotificationResponse,
} from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { RealtimeConnection } from '@hos/shared/realtime';
import { patchState, signalStore, withComputed, withHooks, withMethods, withState } from '@ngrx/signals';

/** Every staff role holds it (task 2.7). */
export const NOTIFICATIONS_PERMISSION = 'notifications.view';

/** To the recipient's user group (`NotificationsMessageTypes.Created`). */
export const NOTIFICATION_CREATED = 'notifications.created';

/** Icon per kind (design-tokens.md §3) and the translation key of its text: `notifications.kind.<kind>`. */
export const NOTIFICATION_ICON: Readonly<Record<string, IconName>> = {
  'task-assigned': 'assignment',
  'work-order-assigned': 'handyman',
  conflict: 'error',
  'room-ready': 'verified',
  'return-to-service': 'build',
  'oos-prolonged': 'schedule',
  'stock-low': 'kitchen',
  'dining-loss': 'restaurant',
  'late-charge': 'receipt_long',
  'handover-posted': 'swap_horiz',
  'handover-approved': 'task_alt',
  'guest-emergency': 'emergency_home',
  'concierge-handover': 'support_agent',
  'late-check-out-request': 'more_time',
  'concierge-order-approval': 'pending_actions',
  'recovery-case-opened': 'crisis_alert',
  'recovery-credit-approval': 'price_check',
  'recovery-credit-owner-alert': 'policy',
  automation: 'bolt',
  'automation-loop-prevented': 'block',
};

/** Colour = meaning: critical red, warning amber; information stays neutral. */
export const NOTIFICATION_TONE: Readonly<Record<string, string>> = {
  critical: 'text-hos-danger',
  warning: 'text-hos-warning',
  info: 'text-hos-text-secondary',
};

interface NotificationsState {
  readonly unread: number;
  readonly items: readonly NotificationResponse[];
  /** Bumped by every new notification while the app is open (the bell's polite announcement). */
  readonly arrived: number;
}

const initialState: NotificationsState = { unread: 0, items: [], arrived: 0 };

/**
 * The bell (task 2.7): unread count and the latest notifications of the user in the selected property. A new one
 * arrives as a hint on the user's group and is loaded through the API; reloaded after a reconnect. Provided by the shell.
 */
export const NotificationsStore = signalStore(
  withState(initialState),
  withComputed((store) => ({
    hasUnread: computed(() => store.unread() > 0),
  })),
  withMethods((store, api = inject(Api)) => {
    let generation = 0;
    const load = async (): Promise<void> => {
      const current = ++generation;
      try {
        const response = await api.invoke(listMyNotifications);
        if (current === generation) {
          patchState(store, { unread: response.unread, items: response.items });
        }
      } catch {
        // Keep what the bell shows; the next hint or reconnect loads again.
      }
    };
    return {
      load,
      async markRead(id: string): Promise<void> {
        const item = store.items().find((candidate) => candidate.id === id);
        if (!item || item.readAt) {
          return;
        }
        patchState(store, {
          unread: Math.max(0, store.unread() - 1),
          items: store
            .items()
            .map((candidate) => (candidate.id === id ? { ...candidate, readAt: new Date().toISOString() } : candidate)),
        });
        try {
          await api.invoke(markNotificationRead, { id });
        } finally {
          await load();
        }
      },
      async markAllRead(): Promise<void> {
        patchState(store, { unread: 0 });
        try {
          await api.invoke(markAllNotificationsRead);
        } finally {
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
    const allowed = computed(
      () => auth.currentProperty() !== null && auth.permissionSet().has(NOTIFICATIONS_PERMISSION),
    );
    const subscriptions: (() => void)[] = [];
    return {
      onInit() {
        subscriptions.push(
          realtime.onMessage(NOTIFICATION_CREATED, () => {
            if (allowed()) {
              patchState(store, { arrived: store.arrived() + 1 });
              void store.load();
            }
          }),
          realtime.onReconnected(() => allowed() && void store.load()),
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
