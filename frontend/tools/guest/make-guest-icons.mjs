// Renders the guest app's install icons (task 3.2, ADR-0023) from one SVG with Playwright's Chromium:
// apps/guest/public/icons/icon-192.png, icon-512.png and icon-512-maskable.png (safe zone: the mark stays inside the
// central 80 %). Run by hand after changing the mark: `node tools/guest/make-guest-icons.mjs`. Colours are the design
// tokens' light background and brand (docs/design/design-tokens.md); no text, so no product name in the image.
import { chromium } from '@playwright/test';
import { mkdirSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const out = join(fileURLToPath(new URL('.', import.meta.url)), '..', '..', 'apps', 'guest', 'public', 'icons');
mkdirSync(out, { recursive: true });

// A vault (barrel arch) over a key-shaped door: the guest's access to their room.
const mark = (scale) => `
  <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512" width="512" height="512">
    <rect width="512" height="512" fill="#F6F2EB"/>
    <g transform="translate(256 256) scale(${scale}) translate(-256 -256)" fill="none" stroke="#1F1F1F" stroke-width="28" stroke-linecap="round" stroke-linejoin="round">
      <path d="M120 392 V236 a136 136 0 0 1 272 0 V392"/>
      <path d="M86 392 H426"/>
      <circle cx="256" cy="262" r="34"/>
      <path d="M256 296 V352"/>
    </g>
  </svg>`;

const browser = await chromium.launch();
const page = await browser.newPage();
for (const [name, size, scale] of [
  ['icon-192.png', 192, 1],
  ['icon-512.png', 512, 1],
  ['icon-512-maskable.png', 512, 0.72],
]) {
  await page.setViewportSize({ width: size, height: size });
  await page.setContent(
    `<html><body style="margin:0">${mark(scale).replace('width="512" height="512"', `width="${size}" height="${size}"`)}</body></html>`,
  );
  await page.locator('svg').screenshot({ path: join(out, name), omitBackground: false });
}
await browser.close();
console.log(`Icons written to ${out}`);
