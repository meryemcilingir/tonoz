import { APIRequestContext } from '@playwright/test';
import { expect, test } from './support/fixtures';
import { outboxDrain, outboxMark, outboxPending, psql } from './support/outbox';
import { sandboxSession, signInToSandbox } from './support/sandbox';
import { addDays, businessDate } from './support/staff';

interface Folio {
  entries: { category: string | null; businessDate: string; type: string }[];
}

/**
 * F-5 Night audit (apps-pages-and-flows.md §4): the front office manager runs the night audit — no-shows marked, room
 * charges posted, figures recorded, business date advanced — and running it again the same night changes nothing.
 * The audit moves the whole hotel to the next business date, so it runs in a hotel of its own: a demo sandbox, a fresh
 * copy of the template hotel on today's date (the design brief's picture), deleted afterwards. The suite's shared
 * template hotel stays on today, and the test can run any number of times a day.
 */
test('F-5 the night audit closes the day, posts room charges once and cannot run twice', async ({
  page,
  baseURL,
  sandbox,
}) => {
  test.setTimeout(120_000);
  // The role that closes the day at the front desk, signed in through the demo's role switch (FDM, `night-audit.run`).
  const frontOffice = await sandboxSession(baseURL ?? '', sandbox, 'FrontOfficeManager');
  const { api } = frontOffice;
  const property = String(frontOffice.session.propertyId);
  const audited = await businessDate(api);
  const guest = await stayingTonight(api, audited);

  await signInToSandbox(page, frontOffice);
  await page.getByRole('navigation').getByRole('link', { name: 'Night Audit' }).click();
  await expect(page.getByRole('heading', { name: 'Night Audit', level: 1 })).toBeVisible();
  const before = stayovers(property, audited);
  const mark = outboxMark();
  await page.getByRole('button', { name: 'Run night audit' }).click();

  // Every step completed, the day is closed and the header shows the next business date.
  const steps = page.getByTestId('audit-steps').getByRole('listitem');
  await expect(steps).toHaveCount(5);
  await expect(page.getByTestId('audit-steps').locator('[data-status="Completed"]')).toHaveCount(5);
  await expect(page.getByTestId('audit-completed')).toBeVisible();
  expect(await businessDate(api)).toBe(addDays(audited, 1));

  // Measurement (performance-measurements.md §1): how long the outboxes take to deliver the audit's events.
  await expect.poll(outboxPending, { timeout: 60_000, intervals: [250] }).toBe(0);
  const drain = outboxDrain(mark);
  const slowest = drain.outboxes.map((outbox) => `${outbox.outbox} ${outbox.events}/${outbox.maxWaitMs} ms`).join(', ');
  test.info().annotations.push({
    type: 'outbox drain',
    description: `${drain.events} events drained in ${drain.drainMs} ms (per outbox events/max wait: ${slowest})`,
  });
  console.log(`Night audit: ${drain.events} events drained in ${drain.drainMs} ms (${slowest})`);

  // H6 on the demo hotel: stayovers of the audited day that never started expired; started ones (the design brief's
  // 103, 207, 301) are kept, their rooms stay Cleaning and get no stayover for the new date; departures do not expire.
  const after = stayovers(property, audited);
  expect(before.notStarted.length).toBeGreaterThan(0);
  expect(before.inProgress.length).toBeGreaterThan(0);
  for (const task of before.notStarted) {
    expect(after.status.get(task.id), `stayover in ${task.room}`).toBe('Expired');
  }
  for (const task of before.inProgress) {
    expect(after.status.get(task.id), `stayover in ${task.room}`).toBe('InProgress');
    expect(after.cleanliness.get(task.room), `room ${task.room}`).toBe('Cleaning');
    expect(after.newDayRooms, `room ${task.room}`).not.toContain(task.room);
  }
  for (const task of before.departures) {
    expect(after.status.get(task.id), `departure in ${task.room}`).toBe(task.status);
  }

  // The in-house guest's folio has exactly one room charge for the audited date (B3).
  // Billing posts it from the audit's event, so it may arrive a moment later.
  const roomCharges = async () => {
    const folio = (await (await api.get(`/api/folios?stayId=${guest}`)).json()) as Folio;
    return folio.entries.filter((entry) => entry.category === 'Room' && entry.businessDate === audited).length;
  };
  await expect.poll(roomCharges, { timeout: 10_000 }).toBe(1);

  // Again the same night: refused, nothing changes.
  await page.getByRole('button', { name: 'Run night audit' }).click();
  await expect(page.getByTestId('audit-message')).toContainText('is not over yet');
  expect(await businessDate(api)).toBe(addDays(audited, 1));
  await api.dispose();
});

interface TaskRow {
  id: string;
  room: string;
  type: string;
  status: string;
}

/** The property's cleaning tasks of `date` (and the stayovers of the day after), read from the database. */
function stayovers(property: string, date: string) {
  const tasks: TaskRow[] = psql(
    `SELECT t.id, r.number, t.type, t.status FROM housekeeping.cleaning_tasks t JOIN property.rooms r ON r.id = t.room_id
     WHERE t.property_id = '${property}' AND t.business_date = '${date}' AND t.type IN ('Stayover', 'Departure')`,
  ).map((line) => {
    const [id, room, type, status] = line.split('|');
    return { id, room, type, status };
  });
  const stayover = (task: TaskRow) => task.type === 'Stayover';
  return {
    notStarted: tasks.filter((task) => stayover(task) && (task.status === 'Open' || task.status === 'Assigned')),
    inProgress: tasks.filter((task) => stayover(task) && task.status === 'InProgress'),
    departures: tasks.filter((task) => task.type === 'Departure'),
    status: new Map(tasks.map((task) => [task.id, task.status])),
    cleanliness: new Map(
      psql(
        `SELECT r.number, c.state FROM housekeeping.room_cleanliness c JOIN property.rooms r ON r.id = c.room_id WHERE c.property_id = '${property}'`,
      ).map((line) => line.split('|') as [string, string]),
    ),
    newDayRooms: psql(
      `SELECT r.number FROM housekeeping.cleaning_tasks t JOIN property.rooms r ON r.id = t.room_id
       WHERE t.property_id = '${property}' AND t.type = 'Stayover' AND t.business_date = '${date}'::date + 1`,
    ),
  };
}

/** An in-house stay with a night on `date` (a guest leaving that day has no room charge for it). */
async function stayingTonight(api: APIRequestContext, date: string): Promise<string> {
  const stays = (await (await api.get('/api/stays')).json()) as { id: string; expectedDeparture: string }[];
  const stay = stays.find((candidate) => candidate.expectedDeparture > date);
  if (!stay) {
    throw new Error('No guest stays tonight in the demo hotel.');
  }
  return stay.id;
}
