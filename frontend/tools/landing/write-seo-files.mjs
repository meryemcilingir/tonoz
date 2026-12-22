// robots.txt and sitemap.xml of the landing page (task 2.13), written before every build (Nx target `landing:seo-files`)
// into apps/landing/generated/ (git-ignored), which the build copies to the site root. Both need the absolute site
// URL, and that contains the product name, so it is read from its single source (libs/shared/util/src/lib/product.ts,
// PRODUCT_SITE_URL) instead of being written into a static file.
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const workspace = join(fileURLToPath(new URL('.', import.meta.url)), '..', '..');
const source = readFileSync(join(workspace, 'libs', 'shared', 'util', 'src', 'lib', 'product.ts'), 'utf8');
const match = /export const PRODUCT_SITE_URL = '(https:\/\/[^']+)';/.exec(source);
if (!match) {
  console.error('write-seo-files: PRODUCT_SITE_URL not found in libs/shared/util/src/lib/product.ts.');
  process.exit(1);
}
const site = match[1].replace(/\/$/, '');

const out = join(workspace, 'apps', 'landing', 'generated');
mkdirSync(out, { recursive: true });

// Everything may be fetched (crawlers render the page with its scripts, styles and fonts); the sitemap lists the one
// public page. The staff app's pages need a sign-in and are not in the sitemap.
writeFileSync(
  join(out, 'robots.txt'),
  ['User-agent: *', 'Allow: /', '', `Sitemap: ${site}/sitemap.xml`, ''].join('\n'),
);

writeFileSync(
  join(out, 'sitemap.xml'),
  [
    '<?xml version="1.0" encoding="UTF-8"?>',
    '<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">',
    `  <url><loc>${site}/</loc></url>`,
    '</urlset>',
    '',
  ].join('\n'),
);
console.log(`write-seo-files: robots.txt and sitemap.xml for ${site}`);
