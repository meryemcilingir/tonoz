import { ApplicationConfig, provideBrowserGlobalErrorListeners, provideZonelessChangeDetection } from '@angular/core';
import { provideClientHydration } from '@angular/platform-browser';

/**
 * The landing page is one prerendered page (Q14): no router, no HTTP, no state. Hydration takes over the prerendered
 * DOM instead of rendering it again.
 */
export const appConfig: ApplicationConfig = {
  providers: [provideBrowserGlobalErrorListeners(), provideZonelessChangeDetection(), provideClientHydration()],
};
