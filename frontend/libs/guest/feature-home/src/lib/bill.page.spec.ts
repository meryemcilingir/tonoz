import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { I18N_OPTIONS } from '@hos/shared/i18n';
import { HUB_CONNECTION_FACTORY, REALTIME_OPTIONS } from '@hos/shared/realtime';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { BillPage } from './bill.page';

const settle = () => new Promise((resolve) => setTimeout(resolve));

const money = (amount: string) => ({ amount, currency: 'EUR' });

describe('guest bill', () => {
  function create() {
    TestBed.configureTestingModule({
      imports: [
        TranslocoTestingModule.forRoot({
          langs: {
            en: {
              bill: {
                title: 'My bill',
                nothingYet: 'Nothing on your bill yet.',
                corrected: 'corrected',
                types: { Charge: 'Charge', Payment: 'Payment', Reversal: 'Correction' },
              },
            },
          },
          translocoConfig: { availableLangs: ['en'], defaultLang: 'en' },
        }),
      ],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: I18N_OPTIONS, useValue: { availableLanguages: ['en'], defaultLanguage: 'en', storageKey: 't' } },
        { provide: REALTIME_OPTIONS, useValue: { hubUrl: '/hubs/guest', accessTokenFactory: () => null } },
        { provide: HUB_CONNECTION_FACTORY, useValue: () => new Promise(() => undefined) },
      ],
    });
    return { fixture: TestBed.createComponent(BillPage), http: TestBed.inject(HttpTestingController) };
  }

  it('shows the balance and every line; a corrected charge stays, marked, next to its correction', async () => {
    const { fixture, http } = create();
    await fixture.whenStable();

    http.expectOne('/api/guest/folio').flush({
      status: 'Open',
      balance: money('0.0000'),
      totalCharges: money('0.0000'),
      totalPayments: money('0.0000'),
      lines: [
        {
          id: 'a',
          type: 'Charge',
          category: 'FoodAndBeverage',
          description: 'Room service 2030-06-12',
          businessDate: '2030-06-12',
          amount: money('29.0000'),
          lowersBalance: false,
          isReversed: true,
        },
        {
          id: 'b',
          type: 'Reversal',
          category: 'FoodAndBeverage',
          description: 'Room service cancelled: Cold',
          businessDate: '2030-06-12',
          amount: money('29.0000'),
          lowersBalance: true,
          isReversed: false,
        },
      ],
    });
    await settle();
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    const lines = Array.from(element.querySelectorAll('[data-testid="guest-bill-lines"] li'));
    const [charge, correction] = lines;
    expect(lines).toHaveLength(2);
    expect(charge?.querySelector('.line-through')?.textContent).toContain('Room service 2030-06-12');
    expect(charge?.textContent).toContain('corrected');
    expect(correction?.textContent).toContain('Correction');
    expect(correction?.textContent).toContain('−');
    expect(element.querySelector('[data-testid="guest-bill-balance"]')?.textContent).toContain('0.00');
  });

  it('a bill that has not opened yet reads as empty, not as an error', async () => {
    const { fixture, http } = create();
    await fixture.whenStable();

    http
      .expectOne('/api/guest/folio')
      .flush({ code: 'billing.stay_not_in_house' }, { status: 404, statusText: 'Not Found' });
    await settle();
    await fixture.whenStable();

    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Nothing on your bill yet.');
    expect((fixture.nativeElement as HTMLElement).querySelector('[role="alert"]')).toBeNull();
  });
});
