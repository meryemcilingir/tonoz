// The landing page as a GitHub Pages site (workflow "Pages"): run in frontend/ after
// `nx build landing --configuration=pages`. `node tools/landing/prepare-pages-site.mjs [dir]` (default
// dist/apps/landing/browser)
//   - writes CNAME with the host of PRODUCT_SITE_URL (libs/shared/util/src/lib/product.ts, the name's single source);
//   - removes index.csr.html, the client-only fallback a static host would serve as a page of its own;
//   - checks the site and fails on the first problem: the prerendered page with its canonical URL, robots.txt and
//     sitemap.xml for the site, the Open Graph image, no staff sign-in link (no staff app on Pages), and that every
//     local file the page and its stylesheets reference (scripts, styles, fonts, screenshots, video, poster, captions)
//     is in the site.
import { existsSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const workspace = join(fileURLToPath(new URL('.', import.meta.url)), '..', '..');
const site = process.argv[2] ?? join(workspace, 'dist', 'apps', 'landing', 'browser');
const product = readFileSync(join(workspace, 'libs', 'shared', 'util', 'src', 'lib', 'product.ts'), 'utf8');
const siteUrl = /export const PRODUCT_SITE_URL = '(https:\/\/[^']+)';/.exec(product)?.[1]?.replace(/\/$/, '');

const problems = [];
const fail = (message) => problems.push(message);

if (!siteUrl) fail('PRODUCT_SITE_URL not found in libs/shared/util/src/lib/product.ts');
if (!existsSync(join(site, 'index.html'))) fail(`${site}/index.html missing (build the landing page first)`);
if (problems.length) finish();

writeFileSync(join(site, 'CNAME'), `${new URL(siteUrl).host}\n`);
rmSync(join(site, 'index.csr.html'), { force: true });

const html = readFileSync(join(site, 'index.html'), 'utf8');
if (!/<h1[\s>]/.test(html)) fail('index.html is not prerendered (no <h1>)');
if (!html.includes(`<link rel="canonical" href="${siteUrl}/">`))
  fail(`index.html has no canonical link to ${siteUrl}/`);
if (!html.includes(`content="${siteUrl}/og-image.png"`)) fail('index.html has no og:image on the site');
if (/>\s*Staff sign-in\s*</.test(html))
  fail('index.html links the staff sign-in, but Pages has no staff app (build with --configuration=pages)');
if (!readText('robots.txt').includes(`Sitemap: ${siteUrl}/sitemap.xml`)) fail('robots.txt does not name the sitemap');
if (!readText('sitemap.xml').includes(`<loc>${siteUrl}/</loc>`)) fail('sitemap.xml does not list the site');

// Local references: src, href, poster and srcset in the page; url() in every stylesheet (fonts).
const references = new Set();
for (const [, , value] of html.matchAll(/\s(src|href|poster)="([^"]+)"/g)) references.add(value);
for (const [, value] of html.matchAll(/\ssrcset="([^"]+)"/g)) {
  for (const candidate of value.split(',')) references.add(candidate.trim().split(/\s+/)[0]);
}
references.add(`${siteUrl}/og-image.png`);
for (const file of readdirSync(site).filter((name) => name.endsWith('.css'))) {
  for (const [, value] of readText(file).matchAll(/url\(["']?([^"')]+)["']?\)/g)) references.add(value);
}

let checked = 0;
for (const reference of references) {
  const path = localPath(reference);
  if (path === null) continue;
  checked++;
  if (!existsSync(join(site, path))) fail(`missing file for "${reference}"`);
}
if (!references.has('/video/product-video.mp4')) fail('the page does not reference the product video');

finish();

function localPath(reference) {
  if (reference.startsWith('#') || reference.startsWith('data:') || reference.startsWith('mailto:')) return null;
  if (reference.startsWith(`${siteUrl}/`)) reference = reference.slice(siteUrl.length);
  else if (/^[a-z]+:/i.test(reference) || reference.startsWith('//')) return null;
  const path = decodeURIComponent(reference.split(/[?#]/)[0]).replace(/^\.?\//, '');
  return path === '' ? 'index.html' : path;
}

function readText(file) {
  return existsSync(join(site, file)) ? readFileSync(join(site, file), 'utf8') : '';
}

function finish() {
  if (problems.length) {
    console.error(`prepare-pages-site: ${problems.length} problem(s)\n- ${problems.join('\n- ')}`);
    process.exit(1);
  }
  console.log(`prepare-pages-site: ${site} ready for ${siteUrl} (CNAME, ${checked} local references present)`);
  process.exit(0);
}
