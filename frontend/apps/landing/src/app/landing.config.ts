import { InjectionToken } from '@angular/core';
import { LANDING_SETTINGS } from './landing.settings';

/** Deployment settings of the landing page, read when the page is prerendered (build time). */
export interface LandingConfig {
  /**
   * The hosted demo's entry page on its own server (`${PRODUCT_DEMO_ORIGIN}/demo`). Without one, the hero's primary
   * button says the demo is coming soon and is disabled.
   */
  readonly demoUrl: string | null;
  /** The staff app's sign-in page; the header link is left out where no staff app is deployed (GitHub Pages). */
  readonly staffSignInUrl: string | null;
  /** The author's LinkedIn profile for the footer; the link is left out while it is not set. */
  readonly linkedInUrl: string | null;
}

export const LANDING_CONFIG = new InjectionToken<LandingConfig>('LANDING_CONFIG', {
  providedIn: 'root',
  factory: () => LANDING_SETTINGS,
});
