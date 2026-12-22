import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, provideRouter, RouterStateSnapshot, UrlTree } from '@angular/router';
import { patchState } from '@ngrx/signals';
import { unprotected } from '@ngrx/signals/testing';
import { anonymousGuard, authGuard, permissionGuard, contextSelectedGuard } from './auth.guards';
import { AuthStore } from './auth.store';
import { sessionResponse } from './session.fixture';

describe('auth guards', () => {
  const route = {} as ActivatedRouteSnapshot;
  const state = { url: '/reports?day=1' } as RouterStateSnapshot;
  const run = (guard: typeof authGuard) => TestBed.runInInjectionContext(() => guard(route, state));
  const url = (result: unknown) => (result instanceof UrlTree ? result.toString() : result);

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
  });

  it('anonymous_user_is_sent_to_login_with_return_url', () => {
    expect(url(run(authGuard))).toBe('/login?returnUrl=%2Freports%3Fday%3D1');
    expect(run(anonymousGuard)).toBe(true);
  });

  it('signed_in_user_without_tenant_is_sent_to_the_property_picker', () => {
    patchState(unprotected(TestBed.inject(AuthStore)), {
      status: 'authenticated',
      session: sessionResponse({ tenantId: null, propertyId: null }),
    });

    expect(run(authGuard)).toBe(true);
    expect(url(run(contextSelectedGuard))).toBe('/select-property');
    expect(url(run(anonymousGuard))).toBe('/command-center');
  });

  it('property_level_user_at_tenant_level_must_pick_a_property_but_organisation_level_user_need_not', () => {
    const auth = TestBed.inject(AuthStore);
    patchState(unprotected(auth), { status: 'authenticated', session: sessionResponse({ propertyId: null }) });
    expect(url(run(contextSelectedGuard))).toBe('/select-property');

    patchState(unprotected(auth), {
      session: sessionResponse({
        propertyId: null,
        roleAssignments: [{ tenantId: 't-1', roleCode: 'OW', scopeType: 'Organization', scopeId: 't-1' }],
      }),
    });
    expect(run(contextSelectedGuard)).toBe(true);
  });

  it('permission_guard_follows_the_permission_set', () => {
    const auth = TestBed.inject(AuthStore);
    patchState(unprotected(auth), { status: 'authenticated', session: sessionResponse(), permissions: ['folio.view'] });

    expect(run(contextSelectedGuard)).toBe(true);
    expect(run(permissionGuard('folio.view'))).toBe(true);
    expect(url(run(permissionGuard('platform.outbox.manage')))).toBe('/command-center');
  });
});
