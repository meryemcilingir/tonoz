import { expect, test } from '@playwright/test';
import { recordCspViolations } from './support/csp';

/**
 * ADR-0022 §7 (owner, task 3.1): the guest device token in localStorage is acceptable only under a strict CSP — no inline
 * and no third-party scripts. The header must be present and strict, the HTML must carry no inline script or style, and
 * the pages must load without a single violation.
 */
test('the guest app is served with a strict CSP and pages load without a violation', async ({ page, request }) => {
  const response = await request.get('/welcome');
  const csp = response.headers()['content-security-policy'] ?? '';
  const directives = new Map<string, string[]>();
  for (const part of csp.split(';')) {
    const [name = '', ...values] = part.trim().split(/\s+/);
    directives.set(name, values);
  }
  directives.delete('');

  expect(csp, 'Content-Security-Policy header').not.toBe('');
  expect(directives.get('default-src')).toEqual(["'none'"]);
  expect(directives.get('script-src')).toEqual(["'self'"]);
  expect(directives.get('style-src')).toEqual(["'self'"]);
  expect(directives.get('frame-ancestors')).toEqual(["'none'"]);
  expect(directives.get('object-src')).toEqual(["'none'"]);
  expect(directives.get('base-uri')).toEqual(["'self'"]);
  for (const values of directives.values()) {
    for (const value of values) {
      // Nothing that lets an injected or foreign script run: no unsafe keywords, no hosts, no schemes but data: images.
      expect(value).not.toMatch(/unsafe-|strict-dynamic|^https?:|^\*$|^[a-z0-9.-]+\.[a-z]{2,}/i);
    }
  }
  expect(response.headers()['x-frame-options']).toBe('DENY');
  expect(response.headers()['referrer-policy']).toBe('no-referrer');

  // The document itself: every script has a src on this origin, no <style>, no inline event handler.
  const html = await response.text();
  expect(html).not.toMatch(/<script(?![^>]*\ssrc=)[^>]*>/i);
  expect(html).not.toMatch(/<script[^>]*\ssrc=["']?(?:https?:)?\/\//i);
  expect(html).not.toMatch(/<style/i);
  expect(html).not.toMatch(/\son[a-z]+=/i);

  const violations = await recordCspViolations(page);
  await page.goto('/welcome');
  await expect(page.getByRole('heading', { name: 'Welcome' })).toBeVisible();
  await page.getByTestId('guest-language').selectOption('ar');
  await expect(page.locator('html')).toHaveAttribute('dir', 'rtl');
  expect(await violations()).toEqual([]);
});

test('the guest origin proxies only the guest API', async ({ request }) => {
  expect((await request.post('/api/sessions', { data: {} })).status()).toBe(404);
  expect((await request.get('/api/stays')).status()).toBe(404);
  expect((await request.post('/api/guest/sessions', { data: { token: 'not-a-token' } })).status()).toBe(401);
});

test('ADR-0023: the service worker caches the app shell only — never API answers', async ({ request }) => {
  const ngsw = (await (await request.get('/ngsw.json')).json()) as {
    dataGroups?: unknown[];
    assetGroups: { urls: string[]; patterns: string[] }[];
    navigationUrls: { positive: boolean; regex: string }[];
  };
  const manifest = (await (await request.get('/manifest.webmanifest')).json()) as {
    display: string;
    start_url: string;
    icons: { sizes: string; type: string }[];
  };

  expect(ngsw.dataGroups ?? []).toEqual([]);
  for (const group of ngsw.assetGroups) {
    for (const entry of [...group.urls, ...group.patterns]) {
      expect(entry).not.toMatch(/^\/?(?:\\\/)?(api|hubs)/);
    }
  }
  expect(ngsw.navigationUrls).toContainEqual(
    expect.objectContaining({ positive: false, regex: expect.stringContaining('api') }),
  );
  expect(ngsw.navigationUrls).toContainEqual(
    expect.objectContaining({ positive: false, regex: expect.stringContaining('hubs') }),
  );
  expect(manifest.display).toBe('standalone');
  expect(manifest.start_url).toBe('/');
  expect(manifest.icons.map((icon) => icon.sizes)).toEqual(expect.arrayContaining(['192x192', '512x512']));
  expect((await request.get('/ngsw-worker.js')).ok()).toBeTruthy();
});

test('initial JavaScript stays under 200 kB gzip', async ({ page }) => {
  const scripts: Promise<number>[] = [];
  page.on('response', (response) => {
    if (response.request().resourceType() === 'script') {
      scripts.push(
        response
          .request()
          .sizes()
          .then((sizes) => sizes.responseBodySize),
      );
    }
  });

  await page.goto('/welcome');
  await expect(page.getByRole('heading', { name: 'Welcome' })).toBeVisible();
  const transferred = (await Promise.all(scripts)).reduce((sum, size) => sum + size, 0);

  test
    .info()
    .annotations.push({ type: 'initial JS (transferred)', description: `${(transferred / 1024).toFixed(1)} kB` });
  expect(transferred).toBeGreaterThan(0);
  expect(transferred).toBeLessThan(200 * 1024);
});
