import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { Router } from '@angular/router';
import { NotificationResponse } from '@hos/shared/api-client';
import { LanguageService, TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import { IconComponent, MatMenu, MatMenuItem, MatMenuTrigger } from '@hos/shared/ui';
import { formatTime } from '@hos/shared/util';
import { NotificationsStore } from '@hos/staff/data-access-notifications';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import {
  notificationIcon,
  notificationParams,
  notificationTextKey,
  notificationTone,
} from '../notifications/notification-text';

/**
 * The bell and its panel (task 2.7): unread count on the bell (the same text in its accessible name), the latest notifications
 * newest first with an icon and a coloured tone only for warnings and critical ones; each is a menu item — selecting
 * one marks it read, closes the panel and opens its page. New notifications are announced politely to screen readers.
 */
@Component({
  selector: 'hos-notification-bell',
  imports: [TranslocoPipe, IconComponent, MatMenu, MatMenuItem, MatMenuTrigger],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'contents' },
  template: `
    <button
      type="button"
      class="relative flex size-11 shrink-0 cursor-pointer items-center justify-center rounded-hos-pill border-0 bg-transparent text-hos-text-primary hover:bg-hos-surface-hover"
      data-testid="notification-bell"
      [attr.aria-label]="
        store.unread()
          ? ('notifications.bellUnread' | transloco: { count: badge() })
          : ('notifications.bell' | transloco)
      "
      [matMenuTriggerFor]="panel"
    >
      <hos-icon [name]="'notifications'" size="md" />
      @if (store.unread()) {
        <span
          aria-hidden="true"
          data-testid="notification-count"
          class="data-text absolute top-1 right-1 flex min-w-4 items-center justify-center rounded-hos-pill bg-hos-danger px-1 text-hos-xs leading-4 font-semibold text-hos-on-danger"
          >{{ badge() }}</span
        >
      }
    </button>
    <span class="sr-only" role="status" aria-live="polite">
      @if (store.arrived()) {
        {{ 'notifications.arrived' | transloco: { count: store.unread() } }}
      }
    </span>

    <mat-menu #panel="matMenu" xPosition="before">
      <!-- A menu holds menu items only (WCAG / ARIA): title and empty text are plain text, every notification an item. -->
      <div class="flex w-80 max-w-[90vw] items-center px-4 pt-2 pb-2 text-hos-sm font-semibold">
        {{ 'notifications.title' | transloco }}
      </div>
      @for (item of store.items(); track item.id) {
        <button
          mat-menu-item
          type="button"
          class="hos-notification-item"
          [class.bg-hos-surface-subtle]="!item.readAt"
          [attr.data-kind]="item.kind"
          [attr.data-unread]="!item.readAt || null"
          (click)="open(item)"
        >
          <span class="flex w-72 max-w-[80vw] items-start gap-3 py-1 whitespace-normal">
            <hos-icon
              [name]="icon(item)"
              size="sm"
              class="mt-0.5"
              [class]="tone(item)"
              [variant]="item.severity === 'critical' ? 'critical' : 'status'"
            />
            <span class="flex min-w-0 flex-1 flex-col gap-0.5 text-hos-sm leading-5">
              <span [class.font-semibold]="!item.readAt">{{ textKey(item) | transloco: params(item) }}</span>
              <span class="data-text text-hos-xs text-hos-text-muted">{{ time(item.createdAt) }}</span>
            </span>
            @if (!item.readAt) {
              <span class="sr-only">{{ 'notifications.unread' | transloco }}</span>
            }
          </span>
        </button>
      } @empty {
        <!-- Disabled item, so the menu always has an item (ARIA: a menu owns menu items). -->
        <button mat-menu-item type="button" disabled>
          <span class="flex items-center gap-3 text-hos-sm"
            ><hos-icon name="notifications_off" size="sm" />{{ 'notifications.empty' | transloco }}</span
          >
        </button>
      }
      <button mat-menu-item type="button" (click)="seeAll()" data-testid="notifications-see-all">
        <span class="flex items-center gap-3 text-hos-sm"
          ><hos-icon name="list" size="sm" />{{ 'notifications.seeAll' | transloco }}</span
        >
      </button>
      @if (store.unread()) {
        <button mat-menu-item type="button" (click)="store.markAllRead()">
          <span class="flex items-center gap-3 text-hos-sm"
            ><hos-icon name="done_all" size="sm" />{{ 'notifications.markAll' | transloco }}</span
          >
        </button>
      }
    </mat-menu>
  `,
})
export class NotificationBellComponent {
  protected readonly store = inject(NotificationsStore);
  /**
   * The count on the bell, at most "9+". The accessible name says the same ("Notifications, 9+ unread"): a name that
   * does not contain the visible text fails WCAG 2.5.3 (axe: label-content-name-mismatch).
   */
  protected readonly badge = computed(() => (this.store.unread() > 9 ? '9+' : String(this.store.unread())));
  private readonly router = inject(Router);
  private readonly languages = inject(LanguageService);
  private readonly businessDay = inject(BusinessDayStore);
  private readonly zone = computed(() => this.businessDay.timeZoneId());

  private readonly transloco = inject(TranslocoService);

  protected icon = notificationIcon;
  protected tone = notificationTone;
  protected textKey = notificationTextKey;

  protected params(item: NotificationResponse): Record<string, string> {
    return notificationParams(item, this.languages.current(), (key) => this.transloco.translate(key));
  }

  protected time(instant: string): string {
    return formatTime(instant, this.languages.current(), this.zone());
  }

  protected async seeAll(): Promise<void> {
    await this.router.navigateByUrl('/notifications');
  }

  protected async open(item: NotificationResponse): Promise<void> {
    void this.store.markRead(item.id);
    if (item.link) {
      await this.router.navigateByUrl(item.link);
    }
  }
}
