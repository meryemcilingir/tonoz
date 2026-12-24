import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { authInterceptor } from '@hos/shared/auth';
import { I18N_OPTIONS } from '@hos/shared/i18n';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { AcceptInvitationPage } from './accept-invitation.page';
import { ForgotPasswordPage } from './forgot-password.page';
import { pendingInvitation, takeLinkSecret } from './link-secret';
import { ResetPasswordPage } from './reset-password.page';

describe('account pages (task 3.8)', () => {
  let backend: HttpTestingController;
  const settle = () => new Promise<void>((resolve) => setTimeout(resolve));

  beforeEach(() => {
    sessionStorage.clear();
    TestBed.configureTestingModule({
      imports: [
        TranslocoTestingModule.forRoot({
          langs: { en: {} },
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

  afterEach(() => {
    backend.verify();
    history.replaceState(null, '', '/');
  });

  function type(element: HTMLElement, selector: string, value: string): void {
    const input = element.querySelector(selector) as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
  }

  it('reads the link secret from the fragment once and removes it from the address bar', () => {
    history.replaceState(null, '', '/reset-password#t=secret-value');

    expect(takeLinkSecret()).toBe('secret-value');
    expect(window.location.hash).toBe('');
    expect(window.location.href).not.toContain('secret-value');
    expect(takeLinkSecret()).toBeNull();
  });

  it('forgot password shows the same confirmation whatever the server knows', async () => {
    const fixture = TestBed.createComponent(ForgotPasswordPage);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;
    type(element, 'input[type="email"]', 'someone@example.test');
    (element.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));

    const request = backend.expectOne('/api/password-resets');
    expect(request.request.body).toEqual({ email: 'someone@example.test' });
    request.flush(null, { status: 202, statusText: 'Accepted' });
    await settle();
    fixture.detectChanges();

    expect(element.querySelector('[data-testid="reset-requested"]')?.textContent).toContain('account.forgot.sent');
  });

  it('reset password without a link says the link is not valid and sends nothing', async () => {
    history.replaceState(null, '', '/reset-password');
    const fixture = TestBed.createComponent(ResetPasswordPage);
    await fixture.whenStable();

    expect((fixture.nativeElement as HTMLElement).querySelector('[role="alert"]')?.textContent).toContain(
      'account.reset.invalid',
    );
  });

  it('an invitation for an existing account keeps the link for after the sign-in and offers the login', async () => {
    history.replaceState(null, '', '/accept-invitation#t=invite-secret');
    const fixture = TestBed.createComponent(AcceptInvitationPage);
    fixture.detectChanges();

    const lookup = backend.expectOne('/api/invitations/lookup');
    expect(lookup.request.body).toEqual({ token: 'invite-secret' });
    lookup.flush({
      email: 'ada@example.test',
      hotel: 'Aurora',
      roleCode: 'REC',
      language: 'en',
      accountExists: true,
      expiresAt: '2030-06-19T07:00:00Z',
    });
    await settle();
    fixture.detectChanges();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('a[href="/login"]')).not.toBeNull();
    expect(element.querySelector('input[type="password"]')).toBeNull();
    expect(pendingInvitation.get()).toBe('invite-secret');
  });

  it('an invalid invitation link forgets the pending secret and says so', async () => {
    history.replaceState(null, '', '/accept-invitation#t=old-secret');
    const fixture = TestBed.createComponent(AcceptInvitationPage);
    fixture.detectChanges();

    backend
      .expectOne('/api/invitations/lookup')
      .flush({ code: 'identity.invitation_invalid', status: 404 }, { status: 404, statusText: 'Not Found' });
    await settle();
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).querySelector('[role="alert"]')?.textContent).toContain(
      'account.invitation.invalid',
    );
    expect(pendingInvitation.get()).toBeNull();
  });
});
