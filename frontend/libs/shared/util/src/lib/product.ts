/**
 * The user-visible product name — the frontend's single source. (ADR-0019): a rename changes this line only. `tools/product-name/check-product-name.mjs` (part of `nx lint shared-util`) fails
 * when the literal appears anywhere else under `apps/` or `libs/`. The internal code name (HospitalityOS, `hos`) is
 * not the product name and never reaches the UI.
 */
export const PRODUCT_NAME = 'Tonoz';

/** Browser tab title: the product name alone, or `<name> — <page>` for a page that has a title of its own. */
export function productTitle(pageTitle?: string): string {
  return pageTitle ? `${PRODUCT_NAME} — ${pageTitle}` : PRODUCT_NAME;
}

/**
 * The public site (landing page, canonical and Open Graph URLs, sitemap). It contains the product name, so it lives in
 * this file too: a rename stays a change of this file only.
 */
export const PRODUCT_SITE_URL = 'https://tonoz.app';

/**
 * The hosted demo's own server (docs/05-delivery/deployment.md): the landing page is static on GitHub Pages at
 * {@link PRODUCT_SITE_URL}, the demo needs the API and runs on this origin. The landing page links here once it runs.
 */
export const PRODUCT_DEMO_ORIGIN = 'https://demo.tonoz.app';

/** The source repository (landing page, isolation playground). */
export const SOURCE_REPOSITORY_URL = 'https://github.com/meryemcilingir/tonoz';
