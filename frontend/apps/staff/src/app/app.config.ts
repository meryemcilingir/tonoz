import { provideHttpClient, withFetch, withInterceptors } from '@angular/common/http';
import {
  ApplicationConfig,
  inject,
  provideBrowserGlobalErrorListeners,
  provideZonelessChangeDetection,
} from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import {
  AuthStore,
  authInterceptor,
  correlationIdInterceptor,
  idempotencyKeyInterceptor,
  provideAuth,
} from '@hos/shared/auth';
import { hotelTimeInterceptor } from '@hos/shared/auth';
import { provideTheme } from '@hos/shared/design-tokens';
import { provideI18n } from '@hos/shared/i18n';
import { REALTIME_OPTIONS } from '@hos/shared/realtime';
import { provideProductIdentity } from '@hos/shared/ui';
import { provideTenantAccent, staffShellRoutes } from '@hos/staff/shell';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideZonelessChangeDetection(),
    // Same origin: the API is reached through the dev proxy or the nginx container, so the refresh cookie is first-party.
    provideHttpClient(
      withFetch(),
      withInterceptors([correlationIdInterceptor, idempotencyKeyInterceptor, authInterceptor, hotelTimeInterceptor]),
    ),
    provideRouter(staffShellRoutes, withComponentInputBinding()),
    // Tab title and head meta tags carry the product name from its single source (PRODUCT_NAME).
    provideProductIdentity(),
    provideI18n({ availableLanguages: ['en', 'tr'], defaultLanguage: 'en', storageKey: 'hos.staff.language' }),
    provideTheme({ storageKey: 'hos.staff.theme' }),
    provideAuth(),
    // The selected tenant's accent colour (contrast-checked), neutral without a session.
    provideTenantAccent(),
    {
      provide: REALTIME_OPTIONS,
      useFactory: () => {
        const auth = inject(AuthStore);
        return { hubUrl: '/hubs/ops', accessTokenFactory: () => auth.freshAccessToken() };
      },
    },
  ],
};
