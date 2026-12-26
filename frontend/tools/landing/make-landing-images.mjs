// Images of the landing page (task 2.13), made from the product screenshots in docs/design/screenshots: WebP files in
// the widths the page's `srcset` lists, light and dark, and the 1200 × 630 social preview image (og-image.png) with the
// wordmark over the light Command Center. Chromium (Playwright's, already a dev dependency) does the decoding,
// scaling and encoding on a canvas, so no image library is needed.
// Run in frontend/ after the screenshots changed: `node tools/landing/make-landing-images.mjs`. The output is
// committed (apps/landing/public/landing/ and apps/landing/public/og-image.png).
// The product video (task 2.14, docs/media) goes to apps/landing/public/video/: the MP4 and its WebVTT captions as they
// are, the poster as WebP. `--media-only` does only that (the Media workflow runs it before committing new media).
import { chromium } from '@playwright/test';
import { copyFileSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const workspace = join(fileURLToPath(new URL('.', import.meta.url)), '..', '..');
const screenshots = join(workspace, '..', 'docs', 'design', 'screenshots');
const publicDir = join(workspace, 'apps', 'landing', 'public');
const out = join(publicDir, 'landing');
mkdirSync(out, { recursive: true });

// Must match the `widths` of each screenshot in apps/landing/src/app/app.ts.
const images = [
  { stem: 'command-center', source: (theme) => `command-center-${theme}.png`, widths: [1440, 960, 640] },
  { stem: 'front-desk', source: (theme) => `front-desk-${theme}.png`, widths: [1440, 960, 640] },
  // v0.2 (task 3.12): the demo hotel during a simulated room-service evening — kitchen, runner and F&B report side by side.
  { stem: 'demo-room-service', source: (theme) => `demo-room-service-${theme}.png`, widths: [1440, 960, 640] },
  { stem: 'my-tasks', source: (theme) => `my-tasks-${theme}-360.png`, widths: [720, 360] },
  // The completed audit fills the top of the page only: the empty lower part is cropped away.
  { stem: 'night-audit', source: (theme) => `night-audit-${theme}.png`, widths: [1440, 960, 640], cropHeight: 540 },
];
const QUALITY = 0.82;
const mediaOnly = process.argv.includes('--media-only');
const media = join(workspace, '..', 'docs', 'media');
const mediaOut = join(publicDir, 'video');

const productName = /export const PRODUCT_NAME = '([^']+)';/.exec(
  readFileSync(join(workspace, 'libs', 'shared', 'util', 'src', 'lib', 'product.ts'), 'utf8'),
)?.[1];
if (!productName) throw new Error('PRODUCT_NAME not found');

const dataUrl = (path, type) => `data:${type};base64,${readFileSync(path).toString('base64')}`;
const fromDataUrl = (url) => Buffer.from(url.slice(url.indexOf(',') + 1), 'base64');

const browser = await chromium.launch();
const page = await browser.newPage();
await page.setContent('<!doctype html><html><body></body></html>');

/** Scales `source` (a data URL, optionally cut to its top `cropHeight` px first) to `width`, encoded as `type`. */
function encode(source, width, type, quality, cropHeight) {
  return page.evaluate(
    async ({ source, width, type, quality, cropHeight }) => {
      const image = new Image();
      image.src = source;
      await image.decode();
      const sourceHeight = cropHeight ?? image.naturalHeight;
      const height = Math.round((sourceHeight * width) / image.naturalWidth);
      const canvas = document.createElement('canvas');
      canvas.width = width;
      canvas.height = height;
      const context = canvas.getContext('2d');
      context.imageSmoothingQuality = 'high';
      context.drawImage(image, 0, 0, image.naturalWidth, sourceHeight, 0, 0, width, height);
      return canvas.toDataURL(type, quality);
    },
    { source, width, type, quality, cropHeight: cropHeight ?? null },
  );
}

// The product video: one poster width (a <video> poster has no srcset); the page shows it at most 1120 px wide.
mkdirSync(mediaOut, { recursive: true });
for (const file of ['product-video.mp4', 'product-video.en.vtt']) {
  copyFileSync(join(media, file), join(mediaOut, file));
  console.log(`video/${file} copied`);
}
const poster = fromDataUrl(
  await encode(dataUrl(join(media, 'product-video-poster.jpg'), 'image/jpeg'), 1280, 'image/webp', QUALITY),
);
writeFileSync(join(mediaOut, 'product-video-poster.webp'), poster);
console.log(`video/product-video-poster.webp ${Math.round(poster.length / 1024)} kB`);
if (mediaOnly) {
  await browser.close();
  process.exit(0);
}

for (const { stem, source, widths, cropHeight } of images) {
  for (const theme of ['light', 'dark']) {
    const png = dataUrl(join(screenshots, source(theme)), 'image/png');
    for (const width of widths) {
      const webp = fromDataUrl(await encode(png, width, 'image/webp', QUALITY, cropHeight));
      writeFileSync(join(out, `${stem}-${theme}-${width}.webp`), webp);
      console.log(`${stem}-${theme}-${width}.webp ${Math.round(webp.length / 1024)} kB`);
    }
  }
}

// Social preview: the wordmark and the value statement on the light background, the Command Center below.
// Colours are the light theme's tokens (docs/design/design-tokens.md §1): --color-bg, --color-text-primary,
// --color-text-secondary, --color-border.
const fonts = join(workspace, 'node_modules', '@fontsource');
const og = await page.evaluate(
  async ({ productName, brandFont, uiFont, screenshot }) => {
    const brand = new FontFace('Brand', `url(${brandFont})`, { weight: '600' });
    const ui = new FontFace('Ui', `url(${uiFont})`, { weight: '400' });
    await Promise.all([brand.load(), ui.load()]);
    document.fonts.add(brand);
    document.fonts.add(ui);

    const canvas = document.createElement('canvas');
    canvas.width = 1200;
    canvas.height = 630;
    const context = canvas.getContext('2d');
    context.fillStyle = '#F6F2EB';
    context.fillRect(0, 0, 1200, 630);

    context.fillStyle = '#1F1F1F';
    context.font = '600 80px Brand';
    context.textBaseline = 'alphabetic';
    context.fillText(productName, 64, 120);
    context.fillStyle = '#5E5A54';
    context.font = '400 30px Ui';
    context.fillText('A live operations board for independent hotels', 64, 172);

    const image = new Image();
    image.src = screenshot;
    await image.decode();
    const x = 64;
    const y = 220;
    const width = 1072;
    const height = Math.round((image.naturalHeight * width) / image.naturalWidth);
    context.save();
    context.beginPath();
    context.roundRect(x, y, width, height, 6);
    context.clip();
    context.imageSmoothingQuality = 'high';
    context.drawImage(image, x, y, width, height);
    context.restore();
    context.strokeStyle = '#E3DED6';
    context.lineWidth = 2;
    context.beginPath();
    context.roundRect(x, y, width, height, 6);
    context.stroke();
    return canvas.toDataURL('image/png');
  },
  {
    productName,
    brandFont: dataUrl(
      join(fonts, 'cormorant-garamond', 'files', 'cormorant-garamond-latin-600-normal.woff2'),
      'font/woff2',
    ),
    uiFont: dataUrl(join(fonts, 'ibm-plex-sans', 'files', 'ibm-plex-sans-latin-400-normal.woff2'), 'font/woff2'),
    screenshot: dataUrl(join(screenshots, 'command-center-light.png'), 'image/png'),
  },
);
const ogPng = fromDataUrl(og);
writeFileSync(join(publicDir, 'og-image.png'), ogPng);
console.log(`og-image.png ${Math.round(ogPng.length / 1024)} kB`);

await browser.close();
