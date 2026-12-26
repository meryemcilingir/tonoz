// The guest app's web app manifest, written before every build, serve and test (Nx target `guest:manifest`) into
// apps/guest/generated/ (git-ignored), which the build copies to the app's root. Its install name is the product name
// in every language (owner, 2026-12-26), read from its single source (libs/shared/util/src/lib/product.ts,
// PRODUCT_NAME) instead of being written into a static file — the product-name check keeps it there.
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const workspace = join(fileURLToPath(new URL('.', import.meta.url)), '..', '..');
const source = readFileSync(join(workspace, 'libs', 'shared', 'util', 'src', 'lib', 'product.ts'), 'utf8');
const match = /export const PRODUCT_NAME = '([^']+)';/.exec(source);
if (!match) {
  console.error('write-manifest: PRODUCT_NAME not found in libs/shared/util/src/lib/product.ts.');
  process.exit(1);
}
const name = match[1];

const manifest = {
  name,
  short_name: name,
  start_url: '/',
  scope: '/',
  display: 'standalone',
  background_color: '#F6F2EB',
  theme_color: '#F6F2EB',
  icons: [
    { src: 'icons/icon-192.png', sizes: '192x192', type: 'image/png', purpose: 'any' },
    { src: 'icons/icon-512.png', sizes: '512x512', type: 'image/png', purpose: 'any' },
    { src: 'icons/icon-512-maskable.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' },
  ],
};

const out = join(workspace, 'apps', 'guest', 'generated');
mkdirSync(out, { recursive: true });
writeFileSync(join(out, 'manifest.webmanifest'), JSON.stringify(manifest, null, 2) + '\n');
console.log(`write-manifest: manifest.webmanifest for "${name}"`);
