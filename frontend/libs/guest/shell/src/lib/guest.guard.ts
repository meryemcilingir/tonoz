import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { GuestSession } from '@hos/guest/data-access';

/** Pages of a stay: a session from this device's token, else the welcome page (or "ended" after a check-out). */
export const guestSessionGuard: CanActivateFn = async () => {
  const session = inject(GuestSession);
  const router = inject(Router);
  try {
    if (await session.ensure()) {
      return true;
    }
  } catch {
    // Offline or the API is down: the home page shows its own error and retry.
    return true;
  }
  return router.parseUrl(session.state() === 'ended' ? '/ended' : '/welcome');
};
