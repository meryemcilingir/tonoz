import { HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, from, switchMap, throwError } from 'rxjs';
import { GuestSession } from './guest-session';

/** Guest entry endpoints take a secret in the body and no JWT. */
const ANONYMOUS = ['/api/guest/sessions', '/api/guest/room-entry'];

function needsJwt(request: HttpRequest<unknown>): boolean {
  const path = new URL(request.url, 'http://local').pathname;
  return (
    path.startsWith('/api/guest/') && !ANONYMOUS.some((prefix) => path === prefix || path.startsWith(prefix + '/'))
  );
}

/**
 * Adds the guest JWT to guest API calls (exchanging the device token first when needed), and on a 401 exchanges once
 * more and retries; if that is refused the access has ended and the app shows so.
 */
export const guestAuthInterceptor: HttpInterceptorFn = (request, next) => {
  if (!needsJwt(request)) {
    return next(request);
  }

  const session = inject(GuestSession);
  const router = inject(Router);
  const withBearer = () => {
    const token = session.bearer();
    return next(token ? request.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : request);
  };

  return from(session.ensure()).pipe(
    switchMap(() => withBearer()),
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse) || error.status !== 401) {
        return throwError(() => error);
      }

      return from(session.renew()).pipe(
        switchMap((renewed) => {
          if (!renewed) {
            void router.navigateByUrl('/ended');
            return throwError(() => error);
          }
          return withBearer();
        }),
      );
    }),
  );
};
