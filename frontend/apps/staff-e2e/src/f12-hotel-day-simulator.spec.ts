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
