import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { LanguageService } from '@hos/shared/i18n';
import { RealtimeConnection, RealtimeEnvelope } from '@hos/shared/realtime';
import { NOTIFICATION_CREATED, NotificationsStore } from '@hos/staff/data-access-notifications';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { NotificationsPage } from './notifications.page';

class FakeRealtime {
  private readonly handlers = new Map<string, Set<(envelope: RealtimeEnvelope) => void>>();
  private readonly reconnected = new Set<() => void>();
  onMessage<T>(type: string, handler: (envelope: RealtimeEnvelope<T>) => void): () => void {
    const set = this.handlers.get(type) ?? new Set();
    set.add(handler as (envelope: RealtimeEnvelope) => void);
    this.handlers.set(type, set);
    return () => set.delete(handler as (envelope: RealtimeEnvelope) => void);
  }
  onReconnected(handler: () => void): () => void {
    this.reconnected.add(handler);
    return () => this.reconnected.delete(handler);
  }
  deliver(type: string): void {
    this.handlers
      .get(type)
      ?.forEach((handler) => handler({ type, data: {}, sequence: null, occurredAt: '', correlationId: null }));
  }
  reconnect(): void {
    this.reconnected.forEach((handler) => handler());
  }
}

const item = (id: string, createdAt: string, readAt: string | null = null) => ({
  id,
  kind: 'room-ready',
  severity: 'info',
  parameters: { room: id },
  link: null,
  createdAt,
  readAt,
});

describe('NotificationsPage', () => {
  let backend: HttpTestingController;
  let realtime: FakeRealtime;
  let stable: () => Promise<void>;
  const settle = async () => {
    await new Promise<void>((resolve) => setTimeout(resolve));
    await stable();
  };

  function render(): HTMLElement {
    realtime = new FakeRealtime();
    TestBed.configureTestingModule({
      imports: [
        TranslocoTestingModule.forRoot({
          langs: { en: {} },
          translocoConfig: { availableLangs: ['en'], defaultLang: 'en' },
        }),
      ],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: RealtimeConnection, useValue: realtime },
        { provide: NotificationsStore, useValue: { load: () => Promise.resolve() } },
        { provide: BusinessDayStore, useValue: { timeZoneId: signal('Europe/Istanbul') } },
        { provide: LanguageService, useValue: { current: signal('en') } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(NotificationsPage);
    fixture.autoDetectChanges();
    stable = () => fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  const shown = (page: HTMLElement) =>
    Array.from(page.querySelectorAll('[data-testid="notification-center"] [data-kind]')).length;

  afterEach(() => backend.verify());

  it('a_new_notification_appears_on_top_without_reopening_the_page_and_older_pages_stay', async () => {
    const page = render();
    backend
      .expectOne('/api/notifications')
      .flush({ unread: 1, hasMore: true, items: [item('a', '2026-12-28T10:00:00Z')] });
    await settle();
    page.querySelector<HTMLButtonElement>('[data-testid="notifications-older"]')?.click();
    backend
      .expectOne((request) => request.url === '/api/notifications' && request.params.has('before'))
      .flush({ unread: 1, hasMore: false, items: [item('b', '2026-12-27T10:00:00Z')] });
    await settle();
    expect(shown(page)).toBe(2);

    realtime.deliver(NOTIFICATION_CREATED);
    backend.expectOne('/api/notifications').flush({
      unread: 2,
      hasMore: true,
      items: [item('c', '2026-12-28T11:00:00Z'), item('a', '2026-12-28T10:00:00Z', '2026-12-28T10:30:00Z')],
    });
    await settle();

    const kinds = Array.from(page.querySelectorAll('[data-testid="notification-center"] [data-kind]'));
    expect(kinds).toHaveLength(3);
    expect(kinds[0]?.hasAttribute('data-unread')).toBe(true); // c, new, on top
    expect(kinds[1]?.hasAttribute('data-unread')).toBe(false); // a, read elsewhere meanwhile
  });

  it('a_reconnect_loads_the_newest_page_again', async () => {
    const page = render();
    backend.expectOne('/api/notifications').flush({ unread: 0, hasMore: false, items: [] });
    await settle();

    realtime.reconnect();
    backend
      .expectOne('/api/notifications')
      .flush({ unread: 1, hasMore: false, items: [item('d', '2026-12-28T12:00:00Z')] });
    await settle();

    expect(shown(page)).toBe(1);
  });
});
