import type { LandingConfig } from './landing.config';

/**
 * The settings of the landing page on GitHub Pages (PRODUCT_SITE_URL, workflow "Pages"): a static site without the staff app,
 * so there is no sign-in link. The demo and the staff app run on their own server (`PRODUCT_DEMO_ORIGIN`); once it
 * runs, set `demoUrl` to `${PRODUCT_DEMO_ORIGIN}/demo` and `staffSignInUrl` to `${PRODUCT_DEMO_ORIGIN}/login`.
 */
export const LANDING_SETTINGS: LandingConfig = {
  demoUrl: null,
  staffSignInUrl: null,
  linkedInUrl: null,
};
