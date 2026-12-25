import { expect, test } from './support/fixtures';
import { apiSession, signIn, uniqueName, users } from './support/staff';

/** A real 64 × 48 PNG (solid colour), small enough to keep in the test. */
const PHOTO = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAEAAAAAwCAIAAAAuKetIAAAAZElEQVR4nO3PUQkAIBTAwJfEnEY0liH8OITBAtxm7fN1wwUNaEEDWtCAFjSgBQ1oQQNa0IAWNKAFDWhBA1rQgBY0oAUNaEEDWtCAFjSgBQ1oQQNa0IAWNKAFDWhBA1rQgBY8dgFRfWjxpbubcwAAAABJRU5ErkJggg==',
  'base64',
);

/**
 * Task 3.10: the maintenance supervisor reports a problem with a photo from the phone's camera, and the work order shows
 * it — through a signed URL from the API behind nginx (the upload passes nginx's body limit, the file lands on the
 * volume, the image loads). The room is the test's own.
 */
test('work order photo: reported with a photo, shown on the work order detail', async ({ page, baseURL, ownRooms }) => {
  test.setTimeout(90_000);
  const room = (await ownRooms(1)).room(0);
  const description = uniqueName('Broken lamp');

  await signIn(page, users.maintenance);
  await page.goto('/maintenance/work-orders');
  await page.getByRole('button', { name: 'Report a problem' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('combobox', { name: 'Room' }).click();
  await page.getByRole('option', { name: room.number, exact: true }).click();
  await dialog.getByLabel('What is wrong?').fill(description);
  await dialog
    .getByTestId('work-order-photo-input')
    .setInputFiles({ name: 'lamp.png', mimeType: 'image/png', buffer: PHOTO });
  await dialog.getByRole('button', { name: 'Report', exact: true }).click();
  await expect(page.getByText('Problem reported with its photo.')).toBeVisible();

  // The new work order's detail shows the photo, loaded through its signed URL.
  const api = await apiSession(baseURL ?? '', users.maintenance);
  const orders = (await (await api.get('/api/work-orders')).json()) as { id: string; description: string }[];
  const order = orders.find((candidate) => candidate.description === description);
  expect(order, 'the reported work order is in the list').toBeTruthy();
  await page.goto(`/maintenance/work-orders/${order?.id}`);
  const image = page.getByTestId('work-order-photos').getByRole('img', { name: 'Photo 1 of the problem' });
  await expect(image).toBeVisible();
  await expect.poll(() => image.evaluate((element: HTMLImageElement) => element.naturalWidth)).toBe(64);
  expect(await image.getAttribute('src')).toMatch(/^\/api\/files\?key=tenants%2F/);
  await api.dispose();
});
