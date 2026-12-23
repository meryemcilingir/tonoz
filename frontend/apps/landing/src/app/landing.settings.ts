import type { LandingConfig } from './landing.config';

/**
 * The settings of the landing page inside the web image (deploy/web.Dockerfile), where nginx serves the staff app on
 * the same origin. The GitHub Pages build (configuration `pages`, PRODUCT_SITE_URL) replaces this file with
 * `landing.settings.pages.ts`. The page is static (prerendered, Q14): a change here needs a new build.
 *
 * Once the hosted demo runs (docs/05-delivery/deployment.md), set `demoUrl` to `${PRODUCT_DEMO_ORIGIN}/demo` in both
 * files.
 */
export const LANDING_SETTINGS: LandingConfig = {
  demoUrl: null,
  staffSignInUrl: '/login',
  linkedInUrl: null,
};
