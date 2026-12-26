import { BreakpointObserver } from '@angular/cdk/layout';
import { DOCUMENT, NgTemplateOutlet } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AUTH_ROUTES, AuthStore, HotelClock } from '@hos/shared/auth';
import { ThemeService } from '@hos/shared/design-tokens';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';
import { RealtimeConnection } from '@hos/shared/realtime';
import {
  ConnectionStatusComponent,
  IconComponent,
  MatDivider,
  MatIconButton,
  MatMenu,
  MatMenuItem,
  MatMenuTrigger,
  MatSidenav,
  MatSidenavContainer,
  MatSidenavContent,
  ThemeToggleComponent,
  LANGUAGE_LABELS,
} from '@hos/shared/ui';
import { PRODUCT_NAME, formatDate, formatTime } from '@hos/shared/util';
import { FrontDeskStore } from '@hos/staff/data-access-front-desk';
import { NOTIFICATIONS_PERMISSION, NotificationsStore } from '@hos/staff/data-access-notifications';
import { BusinessDayStore, RoomBoardStore, TimelineStore } from '@hos/staff/data-access-operations';
import { map } from 'rxjs';
import { NotificationBellComponent } from '../notification-bell/notification-bell.component';
import { visibleNavigation } from './navigation';

/** From this width the sidebar is always visible; below it opens as an overlay from the menu button. */
const WIDE = '(min-width: 1024px)';

/** A live connection down this long is reported in a banner; a quick reconnect only shows in the header indicator. */
export const CONNECTION_LOST_AFTER_MS = 5_000;

/**
 * Staff shell (frontend-architecture.md §2; design: docs/design/05-command-center-light.png). Header with brand,
 * current property (switch link), live connection state, theme toggle and the account menu (language, sign-out);
 * sidebar navigation by permission; role pages render in the outlet. Owns the realtime connection for the signed-in
 * session: started here, restarted when the token's tenant/property changes (the server derives groups per
 * connection), stopped on sign-out.
 */
@Component({
  selector: 'hos-shell-layout',
  // One live copy per session, shared by the header and the operations pages (they reload when the property changes).
  providers: [BusinessDayStore, RoomBoardStore, TimelineStore, FrontDeskStore, NotificationsStore],
  imports: [
    NgTemplateOutlet,
    NotificationBellComponent,
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    TranslocoPipe,
    MatSidenavContainer,
    MatSidenav,
    MatSidenavContent,
    MatIconButton,
    MatMenu,
    MatMenuItem,
    MatMenuTrigger,
    MatDivider,
    IconComponent,
    ConnectionStatusComponent,
    ThemeToggleComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'flex h-dvh flex-col bg-hos-bg text-hos-text-primary' },
  template: `
    <ng-template #context>
      @if (canSwitch()) {
        <a
          routerLink="/select-property"
          class="flex h-hos-control-md min-w-0 items-center gap-2 rounded-hos-md border border-hos-border bg-hos-surface px-3 text-hos-sm font-medium text-hos-text-primary no-underline hover:border-hos-border-strong hover:bg-hos-surface-hover"
          [attr.title]="'shell.switchProperty' | transloco"
          (click)="navOpen.set(false)"
        >
          <hos-icon name="apartment" size="sm" class="text-hos-text-secondary" />
          <span class="truncate" data-testid="current-context">{{ contextName() }}</span>
          <span class="sr-only">— {{ 'shell.switchProperty' | transloco }}</span>
          <hos-icon name="expand_more" size="sm" class="ml-auto text-hos-text-secondary" />
        </a>
      } @else {
        <span class="flex min-w-0 items-center gap-2 px-1 text-hos-sm font-medium">
          <hos-icon name="apartment" size="sm" class="text-hos-text-secondary" />
          <span class="truncate" data-testid="current-context">{{ contextName() }}</span>
        </span>
      }
    </ng-template>

    <header
      class="z-(--z-header) flex h-hos-header shrink-0 items-center gap-1 border-b border-hos-border bg-hos-header pr-2 pl-1 sm:gap-2 sm:pr-3 sm:pl-2 lg:gap-3 lg:pl-0"
    >
      @if (!wide()) {
        <button
          mat-icon-button
          type="button"
          [attr.aria-label]="'shell.openNavigation' | transloco"
          [attr.aria-expanded]="navOpen()"
          aria-controls="hos-sidebar"
          (click)="navOpen.set(true)"
        >
          <hos-icon name="menu" />
        </button>
      }
      <a
        [routerLink]="home"
        class="brand-wordmark shrink-0 text-[20px] leading-8 no-underline sm:text-[28px] lg:w-hos-sidebar lg:px-5"
        >{{ productName }}</a
      >

      @if (wide()) {
        <div class="flex min-w-0 items-center border-l border-hos-divider pl-3">
          <ng-container [ngTemplateOutlet]="context" />
        </div>
      }

      <span class="flex-1"></span>

      @if (businessDate(); as date) {
        <div
          class="hidden items-center gap-3 border-hos-divider pe-1 text-hos-sm md:flex"
          data-testid="business-day"
          [attr.title]="'shell.businessDate' | transloco"
        >
          <span class="flex items-center gap-1.5 font-medium">
            <hos-icon name="calendar_today" size="sm" class="text-hos-text-secondary" />
            <span class="sr-only">{{ 'shell.businessDate' | transloco }}:</span>
            <span class="data-text" data-testid="business-date">{{ date }}</span>
          </span>
          @if (businessDay.timeZoneId(); as zone) {
            <span class="hidden text-hos-text-secondary xl:inline" data-testid="time-zone">{{ zone }}</span>
            <time
              class="data-text rounded-hos-sm border border-hos-border bg-hos-surface px-2 py-0.5 font-medium"
              data-testid="property-time"
              [attr.aria-label]="('shell.propertyTime' | transloco) + ' ' + clock()"
              >{{ clock() }}</time
            >
          }
        </div>
      }

      <hos-connection-status [status]="realtime.status()" [compact]="true" />
      @if (hasBell()) {
        <hos-notification-bell />
      }
      <!-- On a phone the header has no room for it: the account menu offers the theme instead. -->
      <hos-theme-toggle class="max-sm:hidden" />

      <button
        type="button"
        class="flex size-9 shrink-0 cursor-pointer items-center justify-center rounded-hos-pill border border-hos-border-strong bg-hos-surface text-hos-xs font-semibold text-hos-text-primary hover:bg-hos-surface-hover"
        [attr.aria-label]="initials() + ' – ' + ('shell.accountMenu' | transloco)"
        [matMenuTriggerFor]="account"
      >
        <!-- The initials are part of the accessible name (WCAG 2.5.3 Label in Name). -->
        <span aria-hidden="true">{{ initials() }}</span>
      </button>

      <mat-menu #account="matMenu" xPosition="before">
        <div class="px-4 pt-2 pb-3">
          <div class="text-hos-sm font-semibold">{{ auth.user()?.displayName }}</div>
          <div class="text-hos-xs text-hos-text-muted">{{ auth.user()?.email }}</div>
        </div>
        <mat-divider />
        <div class="px-4 pt-3 pb-1 text-hos-xs font-medium tracking-wider text-hos-text-muted uppercase">
          {{ 'shell.language' | transloco }}
        </div>
        @for (language of languages.available; track language) {
          <button
            mat-menu-item
            type="button"
            role="menuitemradio"
            [attr.aria-checked]="language === languages.current()"
            [attr.lang]="language"
            (click)="languages.use(language)"
          >
            <span class="flex items-center gap-3">
              <hos-icon [name]="language === languages.current() ? 'check' : 'language'" size="sm" />
              {{ languageLabels[language] ?? language }}
            </span>
          </button>
        }
        <mat-divider />
        <button mat-menu-item type="button" class="sm:hidden!" (click)="theme.toggle()">
          <span class="flex items-center gap-3"
            ><hos-icon [name]="theme.theme() === 'dark' ? 'light_mode' : 'dark_mode'" size="sm" />{{
              (theme.theme() === 'dark' ? 'ui.theme.toLight' : 'ui.theme.toDark') | transloco
            }}</span
          >
        </button>
        <button mat-menu-item type="button" (click)="logout()">
          <span class="flex items-center gap-3"
            ><hos-icon name="logout" size="sm" />{{ 'shell.logout' | transloco }}</span
          >
        </button>
      </mat-menu>
    </header>

    @if (connectionLost(); as message) {
      <div
        class="flex shrink-0 items-start gap-2 border-b border-hos-warning-border bg-hos-warning-bg px-4 py-2 text-hos-sm"
        role="status"
        data-testid="connection-lost"
      >
        <hos-icon name="cloud_off" size="sm" variant="status" class="mt-0.5 text-hos-warning" />
        <span
          ><strong class="font-semibold">{{ 'shell.offline.title' | transloco }}</strong>
          {{ message | transloco }}</span
        >
      </div>
    }

    <mat-sidenav-container class="min-h-0 flex-1" [hasBackdrop]="!wide()">
      <mat-sidenav
        id="hos-sidebar"
        class="w-hos-sidebar"
        [mode]="wide() ? 'side' : 'over'"
        [opened]="wide() || navOpen()"
        [disableClose]="wide()"
        (closedStart)="navOpen.set(false)"
      >
        <div class="flex h-full flex-col">
          @if (!wide()) {
            <div class="border-b border-hos-divider p-3">
              <ng-container [ngTemplateOutlet]="context" />
            </div>
          }
          <nav class="flex-1 px-3 py-4" [attr.aria-label]="'shell.navigation' | transloco">
            @for (section of navigation(); track section.label) {
              <h2 class="mx-3 mt-0 mb-2 text-hos-xs font-medium tracking-wider text-hos-text-muted uppercase">
                {{ section.label | transloco }}
              </h2>
              <ul class="m-0 mb-6 flex list-none flex-col gap-0.5 p-0">
                @for (item of section.items; track item.path) {
                  <li>
                    <a
                      class="flex h-hos-control-md items-center gap-3 rounded-hos-md px-3 text-hos-base font-medium text-hos-text-secondary no-underline hover:bg-hos-surface-hover hover:text-hos-text-primary"
                      [routerLink]="item.path"
                      routerLinkActive="!bg-hos-surface-selected !text-hos-text-primary"
                      ariaCurrentWhenActive="page"
                      [routerLinkActiveOptions]="{ exact: !!item.exact }"
                      (click)="navOpen.set(false)"
                    >
                      <hos-icon [name]="item.icon" />
                      {{ item.label | transloco }}
                    </a>
                  </li>
                }
              </ul>
            }
          </nav>

          <div class="m-3 flex items-center gap-3 rounded-hos-md border border-hos-border bg-hos-surface p-3">
            <span
              class="flex size-9 shrink-0 items-center justify-center rounded-hos-pill bg-hos-surface-selected text-hos-xs font-semibold"
              aria-hidden="true"
              >{{ initials() }}</span
            >
            <span class="min-w-0">
              <span class="block truncate text-hos-sm font-semibold" data-testid="current-user">{{
                auth.user()?.displayName
              }}</span>
              <span class="block truncate text-hos-xs text-hos-text-muted">{{ auth.currentTenant()?.name }}</span>
            </span>
          </div>
        </div>
      </mat-sidenav>

      <mat-sidenav-content>
        <main class="mx-auto w-full max-w-7xl p-4 md:p-6">
          <router-outlet />
        </main>
      </mat-sidenav-content>
    </mat-sidenav-container>
  `,
})
export class ShellLayoutComponent {
  protected readonly productName = PRODUCT_NAME;
  protected readonly home = inject(AUTH_ROUTES).home;
  protected readonly auth = inject(AuthStore);
  protected readonly realtime = inject(RealtimeConnection);
  protected readonly languages = inject(LanguageService);
  protected readonly languageLabels = LANGUAGE_LABELS;
  protected readonly businessDay = inject(BusinessDayStore);
  protected readonly theme = inject(ThemeService);

  /** The browser reports no network at all. */
  private readonly browserOffline = signal(!(globalThis.navigator?.onLine ?? true));
  /** The live connection has been down for {@link CONNECTION_LOST_AFTER_MS} (a short reconnect stays quiet). */
  private readonly liveConnectionLost = signal(false);
  /** Offline state for every page (frontend-architecture.md §6): what is on screen may be out of date. */
  protected readonly connectionLost = computed(() =>
    this.browserOffline() ? 'shell.offline.browser' : this.liveConnectionLost() ? 'shell.offline.text' : null,
  );

  /** Now, refreshed every second (the clock shows minutes; the signal only changes the text when the minute does). */
  private readonly hotelClock = inject(HotelClock);
  private readonly now = signal(this.hotelClock.now());
  protected readonly businessDate = computed(() => {
    const date = this.businessDay.date();
    return date ? formatDate(date, this.languages.current()) : null;
  });
  protected readonly clock = computed(() =>
    formatTime(this.now(), this.languages.current(), this.businessDay.timeZoneId()),
  );
  private readonly router = inject(Router);

  protected readonly wide = toSignal(
    inject(BreakpointObserver)
      .observe(WIDE)
      .pipe(map((state) => state.matches)),
    { initialValue: true },
  );
  protected readonly navOpen = signal(false);
  /** The bell needs a property (notifications are per property) and `notifications.view`. */
  protected readonly hasBell = computed(
    () => this.auth.currentProperty() !== null && this.auth.permissionSet().has(NOTIFICATIONS_PERMISSION),
  );
  protected readonly navigation = computed(() =>
    visibleNavigation(this.auth.permissionSet(), this.auth.currentProperty() !== null),
  );

  protected readonly contextName = computed(() => this.auth.currentProperty()?.name ?? this.auth.currentTenant()?.name);

  protected readonly initials = computed(() =>
    (this.auth.user()?.displayName ?? '')
      .split(/\s+/)
      .filter(Boolean)
      .slice(0, 2)
      .map((part) => part[0]?.toUpperCase())
      .join(''),
  );

  protected readonly canSwitch = computed(() => {
    const tenants = this.auth.tenants();
    return tenants.length > 1 || (tenants[0]?.properties.length ?? 0) > 1;
  });

  constructor() {
    let connectedFor: string | null = null;
    effect(() => {
      const context = this.auth.contextKey();
      untracked(() => {
        if (context === null) {
          // Session ended elsewhere (refresh failed, logout in the picker): back to the login page.
          void this.realtime.stop();
          void this.router.navigateByUrl('/login');
        } else if (connectedFor === null) {
          void this.realtime.start();
        } else if (context !== connectedFor) {
          void this.realtime.restart();
        }
        connectedFor = context;
      });
    });

    let lostTimer: ReturnType<typeof setTimeout> | undefined;
    effect(() => {
      const connected = this.realtime.status() === 'connected' || this.auth.contextKey() === null;
      untracked(() => {
        clearTimeout(lostTimer);
        if (connected) {
          this.liveConnectionLost.set(false);
        } else {
          lostTimer = setTimeout(() => this.liveConnectionLost.set(true), CONNECTION_LOST_AFTER_MS);
        }
      });
    });
    const view = inject(DOCUMENT).defaultView;
    const online = () => this.browserOffline.set(false);
    const offline = () => this.browserOffline.set(true);
    view?.addEventListener('online', online);
    view?.addEventListener('offline', offline);

    const ticker = setInterval(() => this.now.set(this.hotelClock.now()), 1_000);
    inject(DestroyRef).onDestroy(() => {
      clearInterval(ticker);
      clearTimeout(lostTimer);
      view?.removeEventListener('online', online);
      view?.removeEventListener('offline', offline);
      void this.realtime.stop();
    });
  }

  protected async logout(): Promise<void> {
    await this.realtime.stop();
    await this.auth.logout();
  }
}
