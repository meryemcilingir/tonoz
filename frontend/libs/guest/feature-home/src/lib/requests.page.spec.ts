import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { idempotencyKeyInterceptor } from '@hos/shared/auth';
import { I18N_OPTIONS } from '@hos/shared/i18n';
import { HUB_CONNECTION_FACTORY, REALTIME_OPTIONS } from '@hos/shared/realtime';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { RequestsPage } from './requests.page';

const settle = () => new Promise((resolve) => setTimeout(resolve));

describe('guest requests', () => {
  function create() {
    TestBed.configureTestingModule({
      imports: [
        TranslocoTestingModule.forRoot({
          langs: {
            en: {
              requests: {
                limited: 'Please wait {{ minutes }} minutes or call reception.',
                sent: 'Sent.',
                status: { Received: 'Received', Completed: 'Done' },
                categories: { Towels: 'Towels', Other: 'Something else' },
              },
            },
          },
          translocoConfig: { availableLangs: ['en'], defaultLang: 'en' },
        }),
      ],
      providers: [
        provideHttpClient(withInterceptors([idempotencyKeyInterceptor])),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: I18N_OPTIONS, useValue: { availableLanguages: ['en'], defaultLanguage: 'en', storageKey: 't' } },
        { provide: REALTIME_OPTIONS, useValue: { hubUrl: '/hubs/guest', accessTokenFactory: () => null } },
        { provide: HUB_CONNECTION_FACTORY, useValue: () => new Promise(() => undefined) },
      ],
    });
    const fixture = TestBed.createComponent(RequestsPage);
    return { fixture, http: TestBed.inject(HttpTestingController), element: fixture.nativeElement as HTMLElement };
  }

  async function load(fixture: ReturnType<typeof create>['fixture'], http: HttpTestingController) {
    await fixture.whenStable();
    http.expectOne('/api/guest/requests').flush([
      {
        id: 'r1',
        category: 'Towels',
        description: null,
        status: 'Received',
        createdAt: '2026-12-25T09:00:00Z',
        completedAt: null,
      },
    ]);
    http.expectOne('/api/guest/privacy').flush({ roomId: 'room', state: 'None', since: null });
    http.match('/api/guest/stay').forEach((request) => request.flush({}));
    http.match('/api/guest/hotel').forEach((request) => request.flush({ timeZoneId: 'Europe/Istanbul' }));
    await settle();
    await fixture.whenStable();
  }

  it('lists the stay’s requests with their status', async () => {
    const { fixture, http, element } = create();
    await load(fixture, http);

    expect(element.querySelector('[data-request="r1"]')?.textContent).toContain('Received');
  });

  it('sends with an idempotency key and turns the stay limit into the guest’s own words, not an error code', async () => {
    const { fixture, http, element } = create();
    await load(fixture, http);

    (element.querySelector('[data-category="Towels"]') as HTMLInputElement).click();
    await fixture.whenStable();
    (element.querySelector('[data-testid="send-request"]') as HTMLButtonElement).click();
    await settle();

    const post = http.expectOne((request) => request.method === 'POST' && request.url === '/api/guest/requests');
    expect(post.request.headers.get('Idempotency-Key')).toBeTruthy();
    expect(post.request.body).toEqual({ category: 'Towels', description: null, language: 'en' });
    post.flush(
      { code: 'guest-services.too_many_requests', status: 429 },
      { status: 429, statusText: 'Too Many Requests', headers: { 'Retry-After': '240' } },
    );
    await settle();
    await fixture.whenStable();

    const message = element.querySelector('[data-testid="request-limited"]')?.textContent ?? '';
    expect(message).toContain('Please wait 4 minutes or call reception.');
    expect(element.textContent).not.toContain('429');
    expect(element.textContent).not.toContain('too_many_requests');
  });
});
