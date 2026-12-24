import { expect, test } from '@playwright/test';
import { A11Y_THEMES, A11Y_VIEWPORTS, expectNoSeriousA11yViolations } from './support/axe';
import { checkInLink, inHouseGuest, onGuestOrigin, owner, roomLink, staffApi } from './support/stack';

/** Task 3.2: the guest app shell on the compose stack — entry from both QR codes, home, hotel info, languages, RTL. */
test.describe.configure({ mode: 'serial' });

test('check-in QR: the guest lands on their home; the token leaves the address bar and survives a reload', async ({
  page,
}) => {
  const api = await staffApi();
  const guest = await inHouseGuest(api, 0);
  const link = await checkInLink(api, guest.stayId);

  await page.goto(onGuestOrigin(link));

  await expect(page.getByTestId('guest-room')).toContainText(guest.roomNumber);
  await expect(page.getByTestId('guest-greeting')).toContainText('Welcome to');
  expect(new URL(page.url()).hash).toBe('');
  expect(await page.evaluate(() => Object.keys(sessionStorage))).toEqual([]);
  expect(await page.evaluate(() => localStorage.getItem('hos.guest.device'))).toBeTruthy();

  await page.reload();
  await expect(page.getByTestId('guest-room')).toContainText(guest.roomNumber);

  await page.getByRole('link', { name: 'Hotel information' }).click();
  await expect(page.getByRole('heading', { name: 'Hotel information' })).toBeVisible();
  await expect(page.getByTestId('hotel-check-out')).not.toBeEmpty();
  await api.dispose();
});

test('room QR: wrong last name is refused, the booker’s name opens the stay', async ({ page }) => {
  const api = await staffApi();
  const ownerApi = await staffApi(owner);
  const guest = await inHouseGuest(api, 1);
  const link = await roomLink(ownerApi, guest.roomId);

  await page.goto(onGuestOrigin(link));
  await expect(page.getByRole('heading', { name: 'Welcome to your room' })).toBeVisible();
  expect(new URL(page.url()).hash).toBe('');

  await page.getByLabel('Last name').fill('Notthisguest');
  await page.getByRole('button', { name: 'Continue' }).click();
  await expect(page.getByRole('alert')).toContainText('does not match');

  await page.getByLabel('Last name').fill(guest.lastName.toUpperCase());
  await page.getByRole('button', { name: 'Continue' }).click();
  await expect(page.getByTestId('guest-room')).toContainText(guest.roomNumber);
  await api.dispose();
  await ownerApi.dispose();
});

test('language switch at runtime: Arabic is right to left with its own font, loaded only for Arabic', async ({
  page,
}) => {
  const api = await staffApi();
  const guest = await inHouseGuest(api, 0);
  const fontRequests: string[] = [];
  page.on('request', (request) => {
    if (request.url().includes('/fonts/arabic')) {
      fontRequests.push(request.url());
    }
  });

  await page.goto(onGuestOrigin(await checkInLink(api, guest.stayId)));
  await expect(page.getByTestId('guest-room')).toBeVisible();
  await page.getByTestId('guest-language').selectOption('de');
  await expect(page.getByTestId('guest-greeting')).toContainText('Willkommen');
  await expect(page.locator('html')).toHaveAttribute('lang', 'de');
  expect(fontRequests).toEqual([]);

  await page.getByTestId('guest-language').selectOption('ar');
  await expect(page.locator('html')).toHaveAttribute('dir', 'rtl');
  await expect(page.locator('html')).toHaveAttribute('lang', 'ar');
  await expect(page.getByTestId('guest-greeting')).toContainText('أهلاً');
  await expect.poll(() => fontRequests.some((url) => url.endsWith('/fonts/arabic.css'))).toBe(true);

  // The choice is remembered; no reload was needed to switch.
  await page.reload();
  await expect(page.locator('html')).toHaveAttribute('dir', 'rtl');
  await page.getByTestId('guest-language').selectOption('en');
  await expect(page.locator('html')).toHaveAttribute('dir', 'ltr');
  await api.dispose();
});

test('after reception ends the access the guest sees so, and the device forgets it', async ({ page }) => {
  const api = await staffApi();
  const guest = await inHouseGuest(api, 2);
  await page.goto(onGuestOrigin(await checkInLink(api, guest.stayId)));
  await expect(page.getByTestId('guest-room')).toBeVisible();

  expect((await api.delete(`/api/stays/${guest.stayId}/guest-access`)).status()).toBe(204);
  await page.reload();

  await expect(page.getByRole('heading', { name: 'Your guest access has ended' })).toBeVisible();
  expect(await page.evaluate(() => localStorage.getItem('hos.guest.device'))).toBeNull();
  await api.dispose();
});

test('accessibility: entry, home and hotel pages in English and Arabic, light and dark, desktop and phone', async ({
  page,
}, testInfo) => {
  const api = await staffApi();
  const guest = await inHouseGuest(api, 0);
  await page.goto(onGuestOrigin(await checkInLink(api, guest.stayId)));
  await expect(page.getByTestId('guest-room')).toBeVisible();

  for (const language of ['en', 'ar'] as const) {
    await page.getByTestId('guest-language').selectOption(language);
    for (const theme of A11Y_THEMES) {
      await page.emulateMedia({ colorScheme: theme });
      for (const viewport of A11Y_VIEWPORTS) {
        await page.setViewportSize(viewport.size);
        await page.goto('/');
        await expect(page.getByTestId('guest-room')).toBeVisible();
        await expectNoSeriousA11yViolations(page, testInfo, `home ${language} ${theme} ${viewport.name}`);
        await page.goto('/hotel');
        await expect(page.getByTestId('hotel-check-out')).not.toBeEmpty();
        await expectNoSeriousA11yViolations(page, testInfo, `hotel ${language} ${theme} ${viewport.name}`);
        await page.goto('/welcome');
        await expectNoSeriousA11yViolations(page, testInfo, `welcome ${language} ${theme} ${viewport.name}`);
      }
    }
  }
  await api.dispose();
});
