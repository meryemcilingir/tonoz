import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { GuestDiningStore } from '@hos/guest/data-access';
import { idempotencyKeyInterceptor } from '@hos/shared/auth';
import { I18N_OPTIONS } from '@hos/shared/i18n';
import { HUB_CONNECTION_FACTORY, REALTIME_OPTIONS } from '@hos/shared/realtime';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { RoomServicePage } from './room-service.page';

const settle = () => new Promise((resolve) => setTimeout(resolve));

const sandwich = {
  id: 'sandwich',
  name: 'Club sandwich',
  description: 'Chicken, egg',
  price: { amount: '14.5000', currency: 'EUR' },
  allergens: ['Eggs', 'Gluten', 'Milk'],
  available: true,
};
const soup = {
  id: 'soup',
  name: 'Tomato soup',
  description: '',
  price: { amount: '9.0000', currency: 'EUR' },
  allergens: ['Celery'],
  available: true,
};

function menu(myAllergens: { allergen: string; hint: boolean }[], items = [sandwich, soup]) {
  return {
    outlets: [{ id: 'outlet', name: 'Room service', sections: [{ id: 'mains', name: 'Mains', items }] }],
    myAllergens,
  };
}

/** Task 3.4: the guest's room-service page — allergy safety rules (owner, 2026-12-25), the cart, ordering. */
describe('room service', () => {
  function create() {
    TestBed.configureTestingModule({
      imports: [
        TranslocoTestingModule.forRoot({
          langs: {
            en: {
              roomService: {
                allergyNotice: 'Allergies? Please tell our staff before ordering.',
                myAllergens: 'Marked: {{ allergens }}.',
                contains: 'Contains: {{ allergens }}',
                yourAllergy: 'Contains {{ allergens }}, which you told us you are allergic to.',
                confirmAllergy: '{{ items }} contain(s) something you are allergic to.',
                nowUnavailable: 'No longer available: {{ items }}.',
                order: 'Order',
                orderAnyway: 'Order anyway',
              },
              allergens: { Milk: 'milk', Eggs: 'eggs', Gluten: 'gluten', Celery: 'celery' },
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
    const fixture = TestBed.createComponent(RoomServicePage);
    return { fixture, http: TestBed.inject(HttpTestingController), element: fixture.nativeElement as HTMLElement };
  }

  async function load(created: ReturnType<typeof create>, body: ReturnType<typeof menu>) {
    const { fixture, http } = created;
    await fixture.whenStable();
    http.match((request) => request.url === '/api/guest/dining/menu').forEach((request) => request.flush(body));
    http.match('/api/guest/dining/orders').forEach((request) => request.flush([]));
    http.match('/api/guest/stay').forEach((request) => request.flush({}));
    http.match('/api/guest/hotel').forEach((request) => request.flush({ timeZoneId: 'Europe/Istanbul' }));
    await settle();
    await fixture.whenStable();
  }

  afterEach(() => TestBed.inject(GuestDiningStore).clearCart());

  it('always asks guests to tell staff about allergies, also when none are recorded, and never calls a dish safe', async () => {
    const created = create();
    await load(created, menu([]));

    expect(created.element.querySelector('[data-testid="allergy-notice"]')?.textContent).toContain(
      'Please tell our staff',
    );
    expect(created.element.querySelectorAll('[data-testid="item-allergy-warning"]')).toHaveLength(0);
    expect(created.element.textContent?.toLowerCase()).not.toContain('safe');
    expect(
      created.element.querySelector('[data-menu-item="sandwich"] [data-testid="item-allergens"]')?.textContent,
    ).toContain('eggs, gluten, milk');
  });

  it('marks a dish with the guest’s allergen and asks before ordering it; the order is still allowed and carries no prices', async () => {
    const created = create();
    const { fixture, http, element } = created;
    await load(created, menu([{ allergen: 'Milk', hint: false }]));

    expect(
      element.querySelector('[data-menu-item="sandwich"] [data-testid="item-allergy-warning"]')?.textContent,
    ).toContain('milk');
    expect(element.querySelector('[data-menu-item="soup"] [data-testid="item-allergy-warning"]')).toBeNull();

    (element.querySelector('[data-menu-item="sandwich"] [data-testid="add-item"]') as HTMLButtonElement).click();
    await fixture.whenStable();
    (element.querySelector('[data-testid="place-order"]') as HTMLButtonElement).click();
    await fixture.whenStable();

    expect(element.querySelector('[data-testid="allergy-confirm"]')?.textContent).toContain('Club sandwich');
    http.expectNone((request) => request.method === 'POST');

    (element.querySelector('[data-testid="order-anyway"]') as HTMLButtonElement).click();
    await settle();
    const post = http.expectOne((request) => request.method === 'POST' && request.url === '/api/guest/dining/orders');
    expect(post.request.headers.get('Idempotency-Key')).toBeTruthy();
    expect(post.request.body).toEqual({
      outletId: 'outlet',
      lines: [{ menuItemId: 'sandwich', quantity: 1, notes: null }],
      notes: null,
      language: 'en',
    });
    expect(JSON.stringify(post.request.body)).not.toContain('14.5');
  });

  it('an item switched off while it was in the cart is named and taken out of the cart', async () => {
    const created = create();
    const { fixture, http, element } = created;
    await load(created, menu([]));
    (element.querySelector('[data-menu-item="soup"] [data-testid="add-item"]') as HTMLButtonElement).click();
    (element.querySelector('[data-menu-item="sandwich"] [data-testid="add-item"]') as HTMLButtonElement).click();
    await fixture.whenStable();
    (element.querySelector('[data-testid="place-order"]') as HTMLButtonElement).click();
    await settle();

    http
      .expectOne((request) => request.method === 'POST')
      .flush({ code: 'dining.item_unavailable', status: 422 }, { status: 422, statusText: 'Unprocessable Entity' });
    await settle();
    http
      .expectOne((request) => request.url === '/api/guest/dining/menu')
      .flush(menu([], [sandwich, { ...soup, available: false }]));
    await settle();
    await fixture.whenStable();

    expect(element.querySelector('[data-testid="order-unavailable"]')?.textContent).toContain('Tomato soup');
    expect(element.querySelector('[data-cart-line="soup"]')).toBeNull();
    expect(element.querySelector('[data-cart-line="sandwich"]')).not.toBeNull();
    expect(element.textContent).not.toContain('item_unavailable');
  });
});
