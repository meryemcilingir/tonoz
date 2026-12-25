import { Page, request as playwrightRequest } from '@playwright/test';
import { expectNoSeriousA11yViolations } from './support/axe';
import { expect, test } from './support/fixtures';
import { signIn, uniqueName, users } from './support/staff';

/** Mailpit's API (task 3.8): the compose stack sends every e-mail there (docker-compose.yml, port 8025 by default). */
const MAILPIT_URL = process.env['MAILPIT_URL'] ?? 'http://localhost:8025';

/**
 * Task 3.8: the front office manager invites a new receptionist from the Staff page; the invitee opens the e-mailed link
 * (read from Mailpit), chooses a name and password and lands in the app. Then the same account forgets its password,
 * gets a reset link by e-mail and signs in with the new one. Seeded accounts keep their passwords.
 */
test('a receptionist is invited by e-mail, accepts, and later resets the password', async ({
  page,
  baseURL,
}, testInfo) => {
  const email = `${uniqueName('invitee').toLowerCase()}@aurora.test`;

  // The front office manager sends the invitation (only roles they may give are offered).
  await signIn(page, users.frontOffice);
  await page.getByRole('navigation').getByRole('link', { name: 'Staff' }).click();
  await expect(page.getByRole('heading', { name: 'Staff', level: 1 })).toBeVisible();
  await expectNoSeriousA11yViolations(page, testInfo, 'Staff');
  await page.getByLabel('Email').fill(email);
  await page.getByRole('combobox', { name: 'Role' }).click();
  await expect(page.getByRole('option')).toHaveText(['Receptionist']);
  await page.getByRole('option', { name: 'Receptionist' }).click();
  await page.getByRole('button', { name: 'Send invitation' }).click();
  await expect(page.locator(`tr[data-email="${email}"]`).getByTestId('invitation-status')).toContainText('Waiting');
  await signOut(page);

  // The invitee opens the link from the e-mail: name and password, then straight into the app.
  await page.goto(onThisStack(await linkFromEmail(email, '/accept-invitation'), baseURL));
  await expect(page).toHaveURL(/\/accept-invitation$/); // the secret left the address bar
  await expect(page.getByTestId('invitation-summary')).toContainText('Receptionist');
  await expectNoSeriousA11yViolations(page, testInfo, 'Accept invitation');
  await page.getByLabel('Your name').fill('Deniz Yeni');
  await page.getByLabel('New password').fill('Lobby-Bell-2026');
  await page.getByLabel('Repeat the password').fill('Lobby-Bell-2026');
  await page.getByRole('button', { name: 'Accept and sign in' }).click();
  await expect(page).toHaveURL(/\/command-center$/);
  await signOut(page);

  // Forgot password: the same confirmation for any address; the e-mailed link sets a new password.
  await page.goto('/login');
  await page.getByRole('link', { name: 'Forgot password?' }).click();
  await expectNoSeriousA11yViolations(page, testInfo, 'Forgot password');
  await page.getByLabel('Email').fill(email);
  await page.getByRole('button', { name: 'Send link' }).click();
  await expect(page.getByTestId('reset-requested')).toBeVisible();
  await page.goto(onThisStack(await linkFromEmail(email, '/reset-password'), baseURL));
  await expect(page).toHaveURL(/\/reset-password$/);
  await page.getByLabel('New password').fill('Night-Audit-2027');
  await page.getByLabel('Repeat the password').fill('Night-Audit-2027');
  await page.getByRole('button', { name: 'Save password' }).click();
  await expect(page.getByTestId('password-reset-done')).toBeVisible();

  await page.goto('/login');
  await page.getByLabel('Email').fill(email);
  await page.getByLabel('Password').fill('Night-Audit-2027');
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page).toHaveURL(/\/command-center$/);
});

async function signOut(page: Page): Promise<void> {
  await page.context().clearCookies();
  await page.evaluate(() => {
    localStorage.clear();
    sessionStorage.clear();
  });
}

/** The newest e-mail to `to` whose link goes to `path`, as Mailpit received it (waits for the mail queue). */
async function linkFromEmail(to: string, path: string): Promise<string> {
  const mailpit = await playwrightRequest.newContext({ baseURL: MAILPIT_URL });
  try {
    let link: string | undefined;
    await expect
      .poll(
        async () => {
          const search = await mailpit.get(`/api/v1/search?query=${encodeURIComponent(`to:"${to}"`)}`);
          const { messages } = (await search.json()) as { messages: { ID: string }[] };
          for (const message of messages) {
            const body = (await (await mailpit.get(`/api/v1/message/${message.ID}`)).json()) as { Text: string };
            link = body.Text.match(new RegExp(`https?://\\S+${path}#t=\\S+`))?.[0];
            if (link) {
              return true;
            }
          }
          return false;
        },
        { timeout: 20_000 },
      )
      .toBe(true);
    return link ?? '';
  } finally {
    await mailpit.dispose();
  }
}

/** The stack's staff URL may differ from the one in the e-mail (another compose project, the dev server). */
function onThisStack(link: string, baseURL: string | undefined): string {
  const url = new URL(link);
  return `${baseURL ?? url.origin}${url.pathname}${url.hash}`;
}
