import { provideHttpClient, withFetch, withInterceptors } from '@angular/common/http';
import {
  ApplicationConfig,
  isDevMode,
  provideBrowserGlobalErrorListeners,
  provideZonelessChangeDetection,
} from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { provideServiceWorker } from '@angular/service-worker';
import { guestAuthInterceptor } from '@hos/guest/data-access';
import { GUEST_LANGUAGES, guestRoutes } from '@hos/guest/shell';
import { provideTheme } from '@hos/shared/design-tokens';
import { provideI18n } from '@hos/shared/i18n';
import { provideProductIdentity } from '@hos/shared/ui';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideZonelessChangeDetection(),
    // Same origin: nginx (or the dev proxy) forwards /api/guest to the API; only guest endpoints are reachable here.
    provideHttpClient(withFetch(), withInterceptors([guestAuthInterceptor])),
    provideRouter(guestRoutes, withComponentInputBinding()),
    provideProductIdentity(),
    provideI18n({ availableLanguages: GUEST_LANGUAGES, defaultLanguage: 'en', storageKey: 'hos.guest.language' }),
    provideTheme({ storageKey: 'hos.guest.theme' }),
    // ADR-0023: installable, offline app shell; the service worker caches the shell's assets only, never API answers.
    provideServiceWorker('ngsw-worker.js', { enabled: !isDevMode(), registrationStrategy: 'registerWhenStable:30000' }),
  ],
};
