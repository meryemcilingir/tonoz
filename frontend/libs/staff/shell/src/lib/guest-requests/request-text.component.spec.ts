import { TestBed } from '@angular/core/testing';
import { ServiceRequestResponse } from '@hos/shared/api-client';
import { LanguageService } from '@hos/shared/i18n';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { RequestTextComponent } from './request-text.component';

const base: ServiceRequestResponse = {
  id: 'r-1',
  category: 'Other',
  description: 'Bitte noch zwei Handtücher.',
  language: 'de',
  channel: 'GuestApp',
  status: 'Open',
  department: 'FrontOffice',
  priority: 'Normal',
  roomId: 'room-1',
  roomNumber: '305',
  stayId: 's-1',
  reservationId: null,
  arrivalRoomNumbers: [],
  requestedFor: null,
  createdAt: '2026-12-26T09:00:00Z',
  dueAt: '2026-12-26T09:30:00Z',
  breachedAt: null,
  escalationLevel: 0,
  reopenCount: 0,
  completedAt: null,
  routedEntityCreated: false,
  translation: null,
};

describe('RequestTextComponent', () => {
  function render(request: ServiceRequestResponse): { element: HTMLElement; update: () => void } {
    TestBed.configureTestingModule({
      imports: [
        TranslocoTestingModule.forRoot({
          langs: { en: {} },
          translocoConfig: { availableLangs: ['en'], defaultLang: 'en' },
        }),
      ],
      providers: [{ provide: LanguageService, useValue: { current: () => 'en' } }],
    });
    const fixture = TestBed.createComponent(RequestTextComponent);
    fixture.componentRef.setInput('request', request);
    fixture.detectChanges();
    return { element: fixture.nativeElement, update: () => fixture.detectChanges() };
  }

  it('a_translated_request_shows_the_translation_first_and_toggles_to_the_guests_own_words', () => {
    const { element, update } = render({
      ...base,
      translation: { status: 'Translated', text: 'Two more towels, please.', language: 'en', simulated: true },
    });

    expect(element.querySelector('[data-testid="request-translation"]')?.textContent?.trim()).toBe(
      'Two more towels, please.',
    );
    expect(element.querySelector('[data-testid="request-original"]')).toBeNull();

    element.querySelector<HTMLButtonElement>('[data-testid="request-text-toggle"]')?.click();
    update();

    expect(element.querySelector('[data-testid="request-original"]')?.textContent?.trim()).toBe(
      'Bitte noch zwei Handtücher.',
    );
    expect(element.querySelector('[data-testid="request-text-toggle"]')?.getAttribute('aria-pressed')).toBe('true');
  });

  it('without_consent_or_while_pending_staff_read_the_original_only', () => {
    const notAllowed = render({
      ...base,
      translation: { status: 'NotAllowed', text: null, language: null, simulated: false },
    });

    expect(notAllowed.element.querySelector('[data-testid="request-original"]')).not.toBeNull();
    expect(notAllowed.element.querySelector('[data-testid="request-translation-not-allowed"]')).not.toBeNull();
    expect(notAllowed.element.querySelector('[data-testid="request-text-toggle"]')).toBeNull();
  });

  it('a_pending_translation_never_hides_the_original', () => {
    TestBed.resetTestingModule();
    const pending = render(base);

    expect(pending.element.querySelector('[data-testid="request-original"]')?.textContent?.trim()).toBe(
      'Bitte noch zwei Handtücher.',
    );
    expect(pending.element.querySelector('[data-testid="request-text-toggle"]')).toBeNull();
  });
});
