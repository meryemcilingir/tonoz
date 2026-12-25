import { expectNoSeriousA11yViolations } from './support/axe';
import { expect, test } from './support/fixtures';
import { apiSession, book, businessDate, signIn, uniqueName, users } from './support/staff';

/**
 * Task 3.7: the booker becomes a guest profile at booking; reception records a food allergy and a pillow wish on it.
 * The housekeeper opens the same guest and sees the pillow wish only — never the food allergy or the contact data
 * (matrix note 7; the server leaves them out, the page cannot show them).
 */
test('reception records preferences and housekeeping sees only its own', async ({
  page,
  baseURL,
  ownRooms,
}, testInfo) => {
  const own = await ownRooms(1);
  const lastName = uniqueName('Profile');
  const desk = await apiSession(baseURL ?? '');
  const { reservationId } = await book(desk, own.room(0), await businessDate(desk), 1, lastName);
  await desk.dispose();

  await signIn(page, users.receptionist);
  await page.goto(`/reservations/${reservationId}`);
  await page.getByRole('link', { name: 'Guest profile' }).click();
  await expect(page.getByTestId('guest-name')).toContainText(lastName);
  for (const [kind, value] of [
    ['Allergy (food)', 'Peanuts'],
    ['Pillow', 'Two firm pillows'],
  ] as const) {
    await page.getByRole('combobox', { name: 'Type' }).click();
    await page.getByRole('option', { name: kind }).click();
    await page.getByLabel('Details').fill(value);
    await page.getByRole('button', { name: 'Add' }).click();
    await expect(page.getByTestId('guest-preferences')).toContainText(value);
  }
  await expect(page.locator('[data-consent="AiProcessing"]')).toContainText('Not given');
  await expectNoSeriousA11yViolations(page, testInfo, 'Guest profile (front office)');
  const guestUrl = page.url();

  await page.context().clearCookies();
  await page.evaluate(() => localStorage.clear());
  await signIn(page, users.housekeeper);
  await page.goto(new URL(guestUrl).pathname);
  await expect(page.getByTestId('guest-preferences')).toContainText('Two firm pillows');
  await expect(page.getByTestId('guest-preferences')).not.toContainText('Peanuts');
  await expect(page.getByTestId('guest-consents')).toHaveCount(0);
});
