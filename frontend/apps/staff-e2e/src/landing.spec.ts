import { expect, test } from '@playwright/test';
import { PRODUCT_NAME, PRODUCT_SITE_URL, SOURCE_REPOSITORY_URL } from '@hos/shared/util';
import { A11Y_THEMES, A11Y_VIEWPORTS, expectNoSeriousA11yViolations } from './support/axe';

/**
 * The public landing page at the site root (task 2.13), served by the web container next to the staff app
 * (deploy/nginx/staff.conf). Prerendered: the head and the content are in the HTML before any script runs. Stricter
 * than the staff screens: every axe violation fails, not only serious ones.
 */

test('the prerendered HTML names the product in the title, description and Open Graph tags', async ({ request }) => {
  const response = await request.get('/');
  expect(response.ok()).toBe(true);
  const html = await response.text();
  const meta = (attribute: 'name' | 'property', key: string) =>
    new RegExp(`<meta ${attribute}="${key.replace(':', '\\:')}" content="([^"]*)"`).exec(html)?.[1];

  // No JavaScript ran: what a link preview or a crawler gets.
  expect(/<title>([^<]*)<\/title>/.exec(html)?.[1]).toMatch(new RegExp(`^${PRODUCT_NAME} — `));
  expect(meta('name', 'description')).toContain(PRODUCT_NAME);
  expect(meta('property', 'og:site_name')).toBe(PRODUCT_NAME);
  expect(meta('property', 'og:title')).toMatch(new RegExp(`^${PRODUCT_NAME}`));
  expect(meta('property', 'og:description')).toContain(PRODUCT_NAME);
  expect(meta('property', 'og:url')).toBe(`${PRODUCT_SITE_URL}/`);
  expect(meta('property', 'og:image')).toBe(`${PRODUCT_SITE_URL}/og-image.png`);
  expect(meta('name', 'twitter:card')).toBe('summary_large_image');
  expect(html).toContain(`<link rel="canonical" href="${PRODUCT_SITE_URL}/">`);
  expect(html).toContain('A live operations board for independent hotels');

  // The preview image is served and is a PNG.
  const image = await request.get('/og-image.png');
  expect(image.ok()).toBe(true);
  expect(image.headers()['content-type']).toBe('image/png');
});

test('robots.txt and sitemap.xml point search engines at the landing page', async ({ request }) => {
  const robots = await request.get('/robots.txt');
  expect(robots.ok()).toBe(true);
  expect(await robots.text()).toContain(`Sitemap: ${PRODUCT_SITE_URL}/sitemap.xml`);

  const sitemap = await request.get('/sitemap.xml');
  expect(sitemap.ok()).toBe(true);
  expect(await sitemap.text()).toContain(`<loc>${PRODUCT_SITE_URL}/</loc>`);
});

test('hero: the demo is not configured yet, the source link goes to the repository', async ({ page }) => {
  await page.goto('/');

  await expect(page.getByRole('heading', { level: 1 })).toHaveText('A live operations board for independent hotels');
  await expect(page.getByRole('button', { name: 'Live demo coming soon' })).toBeDisabled();
  await expect(page.getByRole('link', { name: 'Try the live demo' })).toHaveCount(0);
  await expect(page.getByRole('link', { name: 'View source on GitHub' })).toHaveAttribute(
    'href',
    SOURCE_REPOSITORY_URL,
  );
  await expect(page.getByRole('heading', { level: 2 })).toHaveText([
    'See it in a minute',
    'One picture for every department',
    "How it's built",
    "What's next",
  ]);
});

test('no third-party request, no cookie and no storage', async ({ page, context, baseURL }) => {
  const origin = new URL(String(baseURL)).origin;
  const foreign: string[] = [];
  page.on('request', (request) => foreign.push(request.url()));

  await page.goto('/');
  // Scroll through the page so that every lazy image loads.
  for (const id of ['video', 'product', 'engineering', 'next']) {
    await page.locator(`#${id}`).scrollIntoViewIfNeeded();
  }
  await page.locator('footer').scrollIntoViewIfNeeded();
  await expect
    .poll(() => page.evaluate(() => [...document.images].every((image) => image.complete && image.naturalWidth > 0)))
    .toBe(true);

  // Only our own origin (data: URLs and the like have none and are not requests to anyone).
  expect(foreign.filter((url) => url.startsWith('http') && new URL(url).origin !== origin)).toEqual([]);
  expect(await context.cookies()).toEqual([]);
  expect(await page.evaluate(() => localStorage.length + sessionStorage.length)).toBe(0);
});

test('the product video is self-hosted, loads only when played and has captions', async ({ page, request }) => {
  const media: string[] = [];
  page.on('request', (request) => {
    if (new URL(request.url()).pathname.startsWith('/video/')) media.push(new URL(request.url()).pathname);
  });
  await page.goto('/');
  const video = page.locator('#video video');
  await video.scrollIntoViewIfNeeded();
  await expect(video).toHaveAttribute('preload', 'none');
  await expect.poll(() => video.evaluate((element: HTMLVideoElement) => element.muted && element.controls)).toBe(true);
  await expect.poll(() => media).toContain('/video/product-video-poster.webp');
  // preload="none": the video itself is not fetched until someone presses play.
  expect(media).not.toContain('/video/product-video.mp4');

  // Served by nginx with the right types; the MP4 answers range requests (seeking), the captions are WebVTT.
  const range = await request.get('/video/product-video.mp4', { headers: { Range: 'bytes=0-1023' } });
  expect(range.status()).toBe(206);
  expect(range.headers()['content-type']).toBe('video/mp4');
  const captions = await request.get('/video/product-video.en.vtt');
  expect(captions.headers()['content-type']).toContain('text/vtt');
  expect(await captions.text()).toMatch(/^WEBVTT\n\n00:00:/);
  const poster = await request.get('/video/product-video-poster.webp');
  expect(poster.headers()['content-type']).toBe('image/webp');
});

test('the staff app keeps its paths next to the landing page', async ({ page }) => {
  await page.goto('/');
  await page.getByRole('link', { name: 'Staff sign-in' }).click();
  await expect(page).toHaveURL(/\/login$/);
  await expect(page.getByRole('button', { name: 'Sign in' })).toBeVisible();

  // A deep link still opens the staff app (here: the sign-in page with the way back).
  await page.goto('/room-board');
  await expect(page).toHaveURL(/\/login\?returnUrl=%2Froom-board$/);
});

for (const viewport of A11Y_VIEWPORTS) {
  for (const theme of A11Y_THEMES) {
    test(`landing page has no accessibility violations (${theme}, ${viewport.name} px)`, async ({ page }, testInfo) => {
      await page.setViewportSize(viewport.size);
      await page.emulateMedia({ colorScheme: theme, reducedMotion: 'reduce' });
      await page.goto('/');
      await expect(page.locator('html')).toHaveAttribute('data-theme', theme);
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible();

      // Nothing wider than the screen (360 px is the narrowest supported width).
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
      expect(overflow).toBeLessThanOrEqual(0);

      await expectNoSeriousA11yViolations(page, testInfo, `Landing (${theme}, ${viewport.name})`, { fail: 'any' });
    });
  }
}
