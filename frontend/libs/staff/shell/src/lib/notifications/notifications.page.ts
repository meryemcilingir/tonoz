import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import {
  Api,
  listMyNotifications,
  markAllNotificationsRead,
  markNotificationRead,
  NotificationResponse,
} from '@hos/shared/api-client';
import { LanguageService, TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import { EmptyStateComponent, IconComponent, LoadErrorComponent, MatButton, MatProgressBar } from '@hos/shared/ui';
import { RealtimeConnection } from '@hos/shared/realtime';
import { formatTime } from '@hos/shared/util';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { NOTIFICATION_CREATED, NotificationsStore } from '@hos/staff/data-access-notifications';
import { notificationIcon, notificationParams, notificationTextKey, notificationTone } from './notification-text';

type Filter = 'all' | 'unread';

/**
 * The notification center (task 3.9, apps-pages-and-flows.md): every notification of the user in this hotel, newest
 * first, unread ones marked in words and weight (never colour alone), "unread only", older pages on demand, mark all as
 * read. Opening one marks it read and goes to its page — the same as the bell, which shows the latest 30. Live like the
 * bell: a new notification (the same realtime hint) or a reconnect loads the newest page again and puts what is new on
 * top, keeping the older pages already shown.
 */
@Component({
  selector: 'hos-notifications-page',
  imports: [TranslocoPipe, IconComponent, MatButton, MatProgressBar, EmptyStateComponent, LoadErrorComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'mx-auto flex w-full max-w-3xl flex-col gap-4' },
  template: `
    <header class="flex flex-wrap items-center justify-between gap-3">
      <h1 class="m-0 text-hos-2xl font-semibold">{{ 'notifications.center.title' | transloco }}</h1>
      <div class="flex flex-wrap items-center gap-2">
        <div
          class="flex rounded-hos-md border border-hos-border"
          role="group"
          [attr.aria-label]="'notifications.center.filter' | transloco"
        >
          @for (option of filters; track option) {
            <button
              type="button"
              class="min-h-(--touch-target-min) px-3 text-hos-sm"
              [class.bg-hos-surface-subtle]="filter() === option"
              [class.font-semibold]="filter() === option"
              [attr.aria-pressed]="filter() === option"
              (click)="show(option)"
              [attr.data-filter]="option"
            >
              {{ 'notifications.center.' + option | transloco }}
            </button>
          }
        </div>
        @if (unread() > 0) {
          <button mat-button type="button" (click)="markAll()" data-testid="notifications-mark-all">
            <hos-icon name="done_all" size="sm" />{{ 'notifications.markAll' | transloco }}
          </button>
        }
      </div>
    </header>
    <p class="m-0 text-hos-sm text-hos-text-secondary" role="status">
      {{ 'notifications.center.unreadCount' | transloco: { count: unread() } }}
    </p>
    @if (failed()) {
      <hos-load-error [message]="'notifications.center.loadFailed' | transloco" (retry)="reload()" />
    } @else if (loading() && items().length === 0) {
      <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
    } @else if (items().length === 0) {
      <hos-empty-state
        icon="notifications_off"
        [title]="(filter() === 'unread' ? 'notifications.center.noUnread' : 'notifications.empty') | transloco"
      />
    } @else {
      <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="notification-center">
        @for (item of items(); track item.id) {
          <li>
            <button
              type="button"
              class="flex w-full cursor-pointer items-start gap-3 rounded-hos-md border border-hos-border p-3 text-start hover:bg-hos-surface-hover"
              [class.bg-hos-surface-subtle]="!item.readAt"
              [attr.data-kind]="item.kind"
              [attr.data-unread]="!item.readAt || null"
              (click)="open(item)"
            >
              <hos-icon
                [name]="icon(item)"
                size="sm"
                class="mt-0.5"
                [class]="tone(item)"
                [variant]="item.severity === 'critical' ? 'critical' : 'status'"
              />
              <span class="flex min-w-0 flex-1 flex-col gap-0.5 text-hos-sm">
                <span [class.font-semibold]="!item.readAt">{{ textKey(item) | transloco: params(item) }}</span>
                <span class="data-text text-hos-xs text-hos-text-muted">{{ time(item.createdAt) }}</span>
              </span>
              @if (!item.readAt) {
                <span class="rounded-hos-pill border border-hos-border px-2 text-hos-xs font-medium">{{
                  'notifications.unread' | transloco
                }}</span>
              }
            </button>
          </li>
        }
      </ul>
      @if (hasMore()) {
        <button
          mat-stroked-button
          type="button"
          class="self-center"
          [disabled]="loading()"
          (click)="older()"
          data-testid="notifications-older"
        >
          {{ 'notifications.center.older' | transloco }}
        </button>
      }
    }
  `,
})
export class NotificationsPage {
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  private readonly bell = inject(NotificationsStore);
  private readonly languages = inject(LanguageService);
  private readonly transloco = inject(TranslocoService);
  private readonly businessDay = inject(BusinessDayStore);
  protected readonly filters: readonly Filter[] = ['all', 'unread'];
  protected readonly filter = signal<Filter>('all');
  protected readonly items = signal<NotificationResponse[]>([]);
  protected readonly unread = signal(0);
  protected readonly hasMore = signal(false);
  protected readonly loading = signal(false);
  protected readonly failed = signal(false);
  private readonly zone = computed(() => this.businessDay.timeZoneId());

  constructor() {
    void this.reload();
    const realtime = inject(RealtimeConnection);
    const offs = [
      realtime.onMessage(NOTIFICATION_CREATED, () => void this.refresh()),
      realtime.onReconnected(() => void this.refresh()),
    ];
    inject(DestroyRef).onDestroy(() => offs.forEach((off) => off()));
  }

  protected icon = notificationIcon;
  protected tone = notificationTone;
  protected textKey = notificationTextKey;

  protected params(item: NotificationResponse): Record<string, string> {
    return notificationParams(item, this.languages.current(), (key) => this.transloco.translate(key));
  }

  protected time(instant: string): string {
    return formatTime(instant, this.languages.current(), this.zone());
  }

  protected show(filter: Filter): void {
    if (this.filter() !== filter) {
      this.filter.set(filter);
      void this.reload();
    }
  }

  protected async reload(): Promise<void> {
    this.items.set([]);
    await this.page(undefined);
  }

  protected async older(): Promise<void> {
    const last = this.items().at(-1);
    await this.page(last?.createdAt);
  }

  protected async open(item: NotificationResponse): Promise<void> {
    if (!item.readAt) {
      this.items.update((items) =>
        items.map((candidate) =>
          candidate.id === item.id ? { ...candidate, readAt: new Date().toISOString() } : candidate,
        ),
      );
      this.unread.update((count) => Math.max(0, count - 1));
      void this.api.invoke(markNotificationRead, { id: item.id }).then(() => this.bell.load());
    }
    if (item.link) {
      await this.router.navigateByUrl(item.link);
    }
  }

  protected async markAll(): Promise<void> {
    await this.api.invoke(markAllNotificationsRead);
    await this.bell.load();
    await this.reload();
  }

  /** The newest page again: new notifications go on top, known ones take their current read state. */
  private async refresh(): Promise<void> {
    if (this.items().length === 0) {
      await this.reload();
      return;
    }
    try {
      const response = await this.api.invoke(listMyNotifications, {
        unreadOnly: this.filter() === 'unread' ? true : undefined,
      });
      const current = new Map(response.items.map((item) => [item.id, item]));
      this.items.update((items) => {
        const known = new Set(items.map((item) => item.id));
        const fresh = response.items.filter((item) => !known.has(item.id));
        return [...fresh, ...items.map((item) => current.get(item.id) ?? item)];
      });
      this.unread.set(response.unread);
    } catch {
      // Keep what the page shows; the next notification or reconnect loads again.
    }
  }

  private async page(before: string | undefined): Promise<void> {
    this.loading.set(true);
    this.failed.set(false);
    try {
      const response = await this.api.invoke(listMyNotifications, {
        before,
        unreadOnly: this.filter() === 'unread' ? true : undefined,
      });
      this.items.update((items) => {
        const known = new Set(items.map((item) => item.id));
        return [...items, ...response.items.filter((item) => !known.has(item.id))];
      });
      this.unread.set(response.unread);
      this.hasMore.set(response.hasMore ?? false);
    } catch {
      this.failed.set(true);
    } finally {
      this.loading.set(false);
    }
  }
}
