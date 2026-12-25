import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { I18N_OPTIONS } from '@hos/shared/i18n';
import { HUB_CONNECTION_FACTORY, REALTIME_OPTIONS } from '@hos/shared/realtime';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { HomePage } from './home.page';

const settle = () => new Promise((resolve) => setTimeout(resolve));

describe('guest home', () => {
  function create() {
    TestBed.configureTestingModule({
      imports: [
        TranslocoTestingModule.forRoot({
          langs: { en: { home: { greeting: 'Welcome to {{ hotel }}', room: 'Room {{ number }}' } } },
          translocoConfig: { availableLangs: ['en'], defaultLang: 'en' },
        }),
      ],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: I18N_OPTIONS, useValue: { availableLanguages: ['en'], defaultLanguage: 'en', storageKey: 't' } },
        // The guest hub is not part of these tests: a connection that never starts.
        { provide: REALTIME_OPTIONS, useValue: { hubUrl: '/hubs/guest', accessTokenFactory: () => null } },
        { provide: HUB_CONNECTION_FACTORY, useValue: () => new Promise(() => undefined) },
      ],
    });
    return { fixture: TestBed.createComponent(HomePage), http: TestBed.inject(HttpTestingController) };
  }

  it('shows the hotel, the room and the stay dates of the guest', async () => {
    const { fixture, http } = create();
    await fixture.whenStable();

    http
      .expectOne('/api/guest/stay')
      .flush({ roomNumber: '204', arrival: '2026-12-22', expectedDeparture: '2026-12-26' });
    http.expectOne('/api/guest/hotel').flush({
      name: 'Aurora Boutique Hotel',
      checkInTime: '15:00:00',
      checkOutTime: '11:00:00',
      timeZoneId: 'Europe/Istanbul',
      accentLight: null,
      accentDark: null,
    });
    await settle();
    await fixture.whenStable();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Welcome to Aurora Boutique Hotel');
    expect(text).toContain('Room 204');
    expect(
      (fixture.nativeElement as HTMLElement).querySelector('[data-testid="guest-departure"]')?.textContent,
    ).toContain('26');
  });

  it('a failed load offers a retry', async () => {
    const { fixture, http } = create();
    await fixture.whenStable();

    http.expectOne('/api/guest/stay').flush({}, { status: 503, statusText: 'Unavailable' });
    http.expectOne('/api/guest/hotel').flush({}, { status: 503, statusText: 'Unavailable' });
    await settle();
    await fixture.whenStable();

    expect((fixture.nativeElement as HTMLElement).querySelector('[role="alert"] button')).not.toBeNull();
  });
});
