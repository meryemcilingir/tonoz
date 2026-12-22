import { InjectionToken } from '@angular/core';

/** Deployment settings of the landing page, read when the page is prerendered (build time). */
export interface LandingConfig {
  /**
   * The hosted demo (deploy/compose.demo.yml). Without one, the hero's primary button says the demo is coming soon and
   * is disabled.
   */
  readonly demoUrl: string | null;
  /** The author's LinkedIn profile for the footer; the link is left out while it is not set. */
  readonly linkedInUrl: string | null;
}

/**
 * The settings the page is built with. The page is static (prerendered, Q14), so a change here needs a new build of
 * the web image. Fill in `demoUrl` once the hosted demo runs (task 2.15) and `linkedInUrl` with the profile address.
 */
export const LANDING_SETTINGS: LandingConfig = {
  demoUrl: null,
  linkedInUrl: null,
};

export const LANDING_CONFIG = new InjectionToken<LandingConfig>('LANDING_CONFIG', {
  providedIn: 'root',
  factory: () => LANDING_SETTINGS,
});
