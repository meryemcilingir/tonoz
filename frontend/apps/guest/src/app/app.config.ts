import { provideHttpClient, withFetch, withInterceptors } from '@angular/common/http';
import {
  ApplicationConfig,
  inject,
  isDevMode,
  provideBrowserGlobalErrorListeners,
  provideZonelessChangeDetection,
} from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { provideServiceWorker } from '@angular/service-worker';
import { guestAuthInterceptor, GuestSession } from '@hos/guest/data-access';
import { GUEST_LANGUAGES, guestRoutes } from '@hos/guest/shell';
import { idempotencyKeyInterceptor } from '@hos/shared/auth';
import { provideTheme } from '@hos/shared/design-tokens';
import { provideI18n } from '@hos/shared/i18n';
import { REALTIME_OPTIONS } from '@hos/shared/realtime';
import { provideProductIdentity } from '@hos/shared/ui';
import { hotelTimeInterceptor } from '@hos/shared/util';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideZonelessChangeDetection(),
    // Same origin: nginx (or the dev proxy) forwards /api/guest to the API; only guest endpoints are reachable here.
    provideHttpClient(
      withFetch(),
      withInterceptors([guestAuthInterceptor, idempotencyKeyInterceptor, hotelTimeInterceptor]),
    ),
    provideRouter(guestRoutes, withComponentInputBinding()),
    provideProductIdentity(),
    provideI18n({ availableLanguages: GUEST_LANGUAGES, defaultLanguage: 'en', storageKey: 'hos.guest.language' }),
    provideTheme({ storageKey: 'hos.guest.theme' }),
    // Task 3.3: the guest hub — one group, the token's own stay; hints only, every screen reloads through the API.
    {
      provide: REALTIME_OPTIONS,
      useFactory: () => {
        const session = inject(GuestSession);
        return {
          hubUrl: '/hubs/guest',
          accessTokenFactory: async () => ((await session.ensure()) ? session.bearer() : null),
        };
      },
    },
    // ADR-0023: installable, offline app shell; the service worker caches the shell's assets only, never API answers.
    provideServiceWorker('ngsw-worker.js', { enabled: !isDevMode(), registrationStrategy: 'registerWhenStable:30000' }),
  ],
};
