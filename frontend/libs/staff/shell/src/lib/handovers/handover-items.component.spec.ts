import { TestBed } from '@angular/core/testing';
import { OpenItemResponse } from '@hos/shared/api-client';
import { LanguageService } from '@hos/shared/i18n';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { HandoverItemsComponent } from './handover-items.component';

const item = (kind: string, overrides: Partial<OpenItemResponse> = {}): OpenItemResponse => ({
  kind,
  sourceId: `${kind}-${Math.random()}`,
  roomNumber: '305',
  detail: null,
  amount: null,
  currency: null,
  openedAt: '2026-12-26T08:00:00Z',
  closedAt: null,
  ...overrides,
});

describe('HandoverItemsComponent', () => {
  function render(items: OpenItemResponse[]): HTMLElement {
    TestBed.configureTestingModule({
      imports: [
        TranslocoTestingModule.forRoot({
          langs: { en: {} },
          translocoConfig: { availableLangs: ['en'], defaultLang: 'en' },
        }),
      ],
      providers: [
        { provide: LanguageService, useValue: { current: () => 'en' } },
        { provide: BusinessDayStore, useValue: { timeZoneId: () => 'Europe/Istanbul' } },
      ],
    });
    const fixture = TestBed.createComponent(HandoverItemsComponent);
    fixture.componentRef.setInput('items', items);
    fixture.detectChanges();
    return fixture.nativeElement;
  }

  it('groups_requests_orders_late_charges_and_work_orders_and_says_when_a_group_is_empty', () => {
    const element = render([
      item('Request', { detail: 'Towels' }),
      item('WorkOrder', { detail: 'Urgent' }),
      item('WorkOrder', { detail: 'Normal' }),
    ]);

    const sections = [...element.querySelectorAll('section')].map((section) => section.getAttribute('data-kind'));
    expect(sections).toEqual(['Request', 'Order', 'LateCharge', 'WorkOrder']);
    expect(element.querySelectorAll('[data-kind="WorkOrder"] li').length).toBe(2);
    expect(element.querySelector('[data-kind="Order"]')?.textContent).toContain('handovers.nothingOpen');
  });

  it('an_item_finished_after_the_handover_says_so_in_words', () => {
    const element = render([item('Order', { amount: 18.5, currency: 'EUR', closedAt: '2026-12-26T09:00:00Z' })]);

    expect(element.querySelector('[data-kind="Order"]')?.textContent).toContain('handovers.doneSince');
    expect(element.querySelector('[data-kind="Order"]')?.textContent).toContain('€18.50');
  });
});
