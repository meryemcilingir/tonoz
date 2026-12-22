import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { authInterceptor, AuthStore } from '@hos/shared/auth';
import { I18N_OPTIONS } from '@hos/shared/i18n';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { LoginPage } from './login/login.page';
import { SelectPropertyPage } from './select-property/select-property.page';
import { SessionResponse } from '@hos/shared/api-client';

const twoProperties: SessionResponse = {
  accessToken: 'access-1',
  accessTokenExpiresAt: new Date(Date.now() + 15 * 60_000).toISOString(),
  user: { id: 'u-1', email: 'reception@aurora.test', displayName: 'Ada', locale: 'en', isPlatformAdmin: false },
  tenantId: 't-1',
  propertyId: null,
  roleAssignments: [
    { tenantId: 't-1', roleCode: 'REC', scopeType: 'Property', scopeId: 'p-1' },
    { tenantId: 't-1', roleCode: 'REC', scopeType: 'Property', scopeId: 'p-2' },
  ],
  tenants: [
    {
      id: 't-1',
      name: 'Aurora Hotels',
      properties: [
        { id: 'p-2', name: 'Aurora Bodrum' },
        { id: 'p-1', name: 'Aurora Istanbul' },
      ],
      accent: null,
    },
  ],
};

describe('staff shell pages', () => {
  let backend: HttpTestingController;
  const settle = () => new Promise<void>((resolve) => setTimeout(resolve));

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [
        TranslocoTestingModule.forRoot({
          langs: { en: { login: { errors: { 'auth.invalid_credentials': 'Email or password is incorrect.' } } } },
          translocoConfig: { availableLangs: ['en'], defaultLang: 'en' },
        }),
      ],
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        {
          provide: I18N_OPTIONS,
          useValue: { availableLanguages: ['en'], defaultLanguage: 'en', storageKey: 'test.lang' },
        },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => backend.verify());

  function fillLogin(element: HTMLElement, email: string, password: string): void {
    const [emailInput, passwordInput] = Array.from(element.querySelectorAll('input'));
    for (const [input, value] of [
      [emailInput, email],
      [passwordInput, password],
    ] as const) {
      if (input) {
        input.value = value;
        input.dispatchEvent(new Event('input'));
      }
    }
    element.querySelector('form')?.dispatchEvent(new Event('submit'));
  }

  it('wrong_credentials_show_the_message_of_the_problem_code_and_clear_the_password', async () => {
    const fixture = TestBed.createComponent(LoginPage);
    const element = fixture.nativeElement as HTMLElement;
    await fixture.whenStable();

    fillLogin(element, 'reception@aurora.test', 'wrong');
    backend
      .expectOne('/api/sessions')
      .flush({ status: 401, code: 'auth.invalid_credentials' }, { status: 401, statusText: 'Unauthorized' });
    await settle();
    await fixture.whenStable();

    expect(element.querySelector('[role="alert"]')?.textContent).toContain('Email or password is incorrect.');
    expect(element.querySelectorAll('input')[1]?.value).toBe('');
  });

  it('login_without_a_usable_context_goes_to_the_property_picker', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    const fixture = TestBed.createComponent(LoginPage);
    fixture.componentRef.setInput('returnUrl', 'https://evil.example/');
    await fixture.whenStable();

    fillLogin(fixture.nativeElement as HTMLElement, 'reception@aurora.test', 'secret');
    backend.expectOne('/api/sessions').flush(twoProperties);
    await settle();
    backend.expectOne('/api/me/permissions').flush({ tenantId: 't-1', propertyId: null, permissions: [] });
    await settle();

    expect(navigate).toHaveBeenCalledWith('/select-property');
  });

  it('picker_lists_the_session_properties_and_selects_one', async () => {
    const auth = TestBed.inject(AuthStore);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    const login = auth.login('reception@aurora.test', 'secret');
    backend.expectOne('/api/sessions').flush(twoProperties);
    await settle();
    backend.expectOne('/api/me/permissions').flush({ tenantId: 't-1', propertyId: null, permissions: [] });
    await login;

    const fixture = TestBed.createComponent(SelectPropertyPage);
    const element = fixture.nativeElement as HTMLElement;
    await fixture.whenStable();
    const buttons = Array.from(element.querySelectorAll('li button')) as HTMLButtonElement[];

    expect(element.textContent).toContain('Aurora Hotels');
    expect(buttons.map((button) => button.textContent?.trim())).toEqual(['Aurora Bodrum', 'Aurora Istanbul']);

    buttons[1]?.click();
    const select = backend.expectOne('/api/sessions/current/select-property');
    expect(select.request.body).toEqual({ tenantId: 't-1', propertyId: 'p-1' });
    select.flush({ ...twoProperties, propertyId: 'p-1' });
    await settle();
    backend.expectOne('/api/me/permissions').flush({ tenantId: 't-1', propertyId: 'p-1', permissions: ['folio.view'] });
    await settle();

    expect(auth.currentProperty()?.name).toBe('Aurora Istanbul');
    expect(navigate).toHaveBeenCalledWith('/command-center');
  });
});
