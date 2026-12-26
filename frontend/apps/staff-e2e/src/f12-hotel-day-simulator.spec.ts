import { expect, test } from '@playwright/test';

/**
 * F-12 Hotel Day Simulator (task 3.11, ADR-0032): in the demo, the visitor picks a scenario and a speed, plays it, sees
 * the steps go by, pauses and finishes it at once — the hotel lives through the real application meanwhile.
 */
test('F-12 a visitor plays the Broken AC scenario, pauses it and finishes it at once', async ({ page }) => {
  test.setTimeout(180_000);
  await page.goto('/login');
  await page.getByRole('link', { name: 'Open the live demo' }).click();
  await page.getByRole('button', { name: 'Start the demo' }).click();
  await expect(page.getByTestId('demo-expiry')).toContainText(/resets in \d h \d+ min/, { timeout: 20_000 });
  const tour = page.getByTestId('demo-tour');
  if (await tour.isVisible()) {
    await tour.getByRole('button', { name: 'Skip tour' }).click();
  }

  const simulator = page.getByTestId('demo-simulator');
  await expect(simulator.getByRole('heading', { name: 'Hotel Day Simulator' })).toBeVisible();
  await simulator.getByRole('combobox').selectOption({ label: 'Broken AC' });
  await simulator.getByRole('group', { name: 'Speed' }).getByRole('button', { name: '60×' }).click();
  await simulator.getByRole('button', { name: 'Play' }).click();

  // The first step (the guest reports the broken air conditioning) plays at once.
  await expect(simulator.getByTestId('simulation-progress')).toContainText(/Broken AC · step [1-9]\d* of 10/, {
    timeout: 30_000,
  });
  await expect(simulator.getByTestId('simulation-last-step')).toContainText('air conditioning', { timeout: 30_000 });

  await simulator.getByRole('button', { name: 'Pause' }).click();
  await expect(simulator.getByRole('button', { name: 'Resume' })).toBeVisible();

  // Finish now: every remaining step plays, the hotel's clock jumping to each.
  await simulator.getByRole('button', { name: 'Finish now' }).click();
  await expect(simulator).toContainText('The scenario has played to the end', { timeout: 120_000 });
});

/**
 * The demo's guest (task 3.12): the role bar's "Guest" shows a guest's check-in QR and a link that opens the guest app in
 * a new tab (the guest app is never framed). The v0.2 presets sign their panels in as the kitchen and the runner.
 */
test('F-12 the demo guest gets a guest app link and the room service preset signs in kitchen and runner', async ({
  page,
}) => {
  test.setTimeout(120_000);
  await page.goto('/login');
  await page.getByRole('link', { name: 'Open the live demo' }).click();
  await page.getByRole('button', { name: 'Start the demo' }).click();
  await expect(page.getByTestId('demo-expiry')).toContainText(/resets in \d h \d+ min/, { timeout: 20_000 });
  const tour = page.getByTestId('demo-tour');
  if (await tour.isVisible()) {
    await tour.getByRole('button', { name: 'Skip tour' }).click();
  }

  await page.getByRole('group', { name: 'Sign in as' }).getByRole('button', { name: 'Guest', exact: true }).click();
  const guest = page.getByTestId('demo-guest');
  await expect(guest.getByRole('img', { name: /Guest app QR code for room/ })).toBeVisible({ timeout: 20_000 });
  await expect(guest.getByTestId('demo-guest-open')).toHaveAttribute('href', /#t=/);
  await expect(guest.getByTestId('demo-guest-open')).toHaveAttribute('target', '_blank');

  await page.getByRole('button', { name: 'Room service', exact: true }).click();
  const panel = (role: string) => page.locator(`section[data-demo-role="${role}"] iframe`).contentFrame();
  await expect(panel('Kitchen').getByRole('heading', { name: 'Kitchen display', level: 1 })).toBeVisible({
    timeout: 20_000,
  });
  await expect(panel('Runner').getByRole('heading', { name: 'Runner', level: 1 })).toBeVisible({ timeout: 20_000 });
  // The preset offers the scenario that shows it at work.
  await expect(page.getByTestId('demo-simulator').getByRole('combobox')).toHaveValue('room-service-evening');
});
