// Product video and GIFs (task 2.14, v0.2 storyline from release 3.13) for docs/media: a visitor's sandbox in the Demo
// environment, driven like a real user with Playwright and recorded, then cut and encoded with ffmpeg.
//
//   a) Command Center overview (general manager)
//   b) guest request: the demo guest's check-in QR opens the guest app on the phone; the guest reports that the air
//      conditioning does not work and the maintenance supervisor's queue shows it at once with its SLA; the hotel's clock
//      runs at 60× (Hotel Day Simulator) and the request escalates — the wait is cut out
//   c) room service: the guest orders a dish with their recorded allergen — marked on the menu and confirmed first —
//      and the kitchen display shows the ticket live; the kitchen accepts and the phone follows without a reload
//   d) live sync: the housekeeper cleans a room on the phone, the receptionist's Room Board follows without a reload
//   e) end card
//
// Run in frontend/: `node tools/media/record-demo.mjs` against a running Demo stack (BASE_URL, default
// http://localhost:8080; OUT, default ../docs/media; WORK, the raw recordings, default a temp folder; FFMPEG, default
// "ffmpeg" with libx264). CI runs it in the "Media" workflow.
//
// Every step waits for what a viewer is meant to see (a heading, a room state, the completed audit) and fails loudly
// when it does not appear: then nothing is encoded, OUT is left as it was and the exit code is 1. The files are written
// only when every scene passed and every size budget holds (MP4 < 8 MB, each GIF < 3 MB).
import { chromium, expect as playwrightExpect } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const BASE = process.env.BASE_URL ?? 'http://localhost:8080';
const OUT = path.resolve(process.env.OUT ?? '../docs/media');
const WORK = path.resolve(process.env.WORK ?? fs.mkdtempSync(path.join(os.tmpdir(), 'product-media-')));
const FFMPEG = process.env.FFMPEG ?? 'ffmpeg';
const STEP_TIMEOUT = 20_000;

const VIDEO = { width: 1280, height: 720 };
const BOARD = { width: 920, height: 720 };
const PHONE = { width: 360, height: 720 };
const MB = 1024 * 1024;
const BUDGET = { video: 8 * MB, gif: 3 * MB };
const NAME = 'product-video';

// The product name and site from their single source (libs/shared/util/src/lib/product.ts), for the title and end cards.
const productSource = fs.readFileSync(new URL('../../libs/shared/util/src/lib/product.ts', import.meta.url), 'utf8');
const productConstant = (constant) => {
  const value = new RegExp(`export const ${constant} = '([^']+)';`).exec(productSource)?.[1];
  if (!value) throw new Error(`${constant} not found in product.ts.`);
  return value;
};
const PRODUCT_NAME = productConstant('PRODUCT_NAME');
const PRODUCT_SITE = new URL(productConstant('PRODUCT_SITE_URL')).host;

// Playwright's own assertions, with timeouts that suit a recording (the default 5 s is short for a cold sandbox).
const expect = playwrightExpect.configure({ timeout: STEP_TIMEOUT });

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const log = (message) => console.log(`[media] ${message}`);

// ---------------------------------------------------------------------------------------------------------------------
// The sandbox: what "Start the demo" does — one sandbox, then each role through the demo's role switch.

async function api(method, url, { headers = {}, body } = {}) {
  const response = await fetch(`${BASE}${url}`, {
    method,
    headers: { 'Content-Type': 'application/json', ...headers },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const text = await response.text();
  if (!response.ok) {
    throw new Error(`${method} ${url} answered ${response.status}: ${text.slice(0, 300)}`);
  }
  return text ? JSON.parse(text) : null;
}

async function createSandbox() {
  const deployment = await api('GET', '/api/deployment');
  if (!deployment?.demo) {
    throw new Error(`${BASE} is not a Demo environment (GET /api/deployment: ${JSON.stringify(deployment)}).`);
  }
  return api('POST', '/api/demo/sandboxes', { body: {} });
}

/** The visitor's demo endpoints of the sandbox (demo token in the header, as the demo shell sends it). */
const demo = (sandbox, method, url, body) =>
  api(method, `/api/demo/sandboxes/${sandbox.id}${url}`, { headers: { 'X-Demo-Token': sandbox.token }, body });

const switchRole = (sandbox, role) =>
  api('POST', `/api/demo/sandboxes/${sandbox.id}/switch-role`, {
    headers: { 'X-Demo-Token': sandbox.token },
    body: { role, hotel: 'Hotel' },
  });

// ---------------------------------------------------------------------------------------------------------------------
// Recording: one browser context per role and screen, each recorded on its own; the time line of every recording is
// kept so the scenes can be cut on the wall clock (a recording starts with its page).

const browser = await chromium.launch();
const recordings = [];
const captions = [];

/**
 * A recorded page signed in as `role`. The app restores a session on start with `POST /api/sessions/current/refresh`;
 * a demo role has no refresh cookie (the demo shell's panels renew through the role switch), so that call is answered
 * with the role's session — as the e2e suite's `signInToSandbox` does.
 */
async function recordedPage(sandbox, role, { viewport, phone = false, name }) {
  const session = await switchRole(sandbox, role);
  const dir = path.join(WORK, name);
  const context = await browser.newContext({
    viewport,
    deviceScaleFactor: 1,
    colorScheme: 'light',
    locale: 'en-GB',
    isMobile: phone,
    hasTouch: phone,
    recordVideo: { dir, size: viewport },
  });
  context.setDefaultTimeout(STEP_TIMEOUT);
  await context.addInitScript(() => {
    localStorage.setItem('hos.staff.language', 'en');
    localStorage.setItem('hos.staff.theme', 'light');
    localStorage.setItem('hos.demo.tourDone', 'true');
  });
  await context.addInitScript({ content: `(${pointerOverlay.toString()})(${phone});` });
  await context.route('**/api/sessions/current/refresh', (route) => route.fulfill({ json: session }));
  const startedAt = Date.now();
  const page = await context.newPage();
  const recording = { name, page, context, startedAt, file: null };
  recordings.push(recording);
  return recording;
}

/** The guest's own phone (no staff session): the guest app on its own origin, opened from the check-in QR link. */
async function recordedGuest(name) {
  const dir = path.join(WORK, name);
  const context = await browser.newContext({
    viewport: PHONE,
    deviceScaleFactor: 1,
    colorScheme: 'light',
    locale: 'en-GB',
    isMobile: true,
    hasTouch: true,
    recordVideo: { dir, size: PHONE },
  });
  context.setDefaultTimeout(STEP_TIMEOUT);
  await context.addInitScript({ content: `(${pointerOverlay.toString()})(true);` });
  const startedAt = Date.now();
  const page = await context.newPage();
  const recording = { name, page, context, startedAt, file: null };
  recordings.push(recording);
  return recording;
}

async function open(recording, url, heading) {
  const { page } = recording;
  await page.goto(`${BASE}${url}`);
  await expect(page.getByRole('heading', { name: heading, level: 1 })).toBeVisible();
  await page.waitForLoadState('networkidle').catch(() => undefined);
}

async function finish(...list) {
  for (const recording of list) {
    const video = recording.page.video();
    await recording.context.close();
    recording.file = await video.path();
  }
}

/** Seconds into the recording at wall-clock time `at`. */
const offset = (recording, at) => Math.max(0, (at - recording.startedAt) / 1000);

// ---------------------------------------------------------------------------------------------------------------------
// What a viewer sees besides the app: a pointer (headless Chromium draws none), a tap ring on the phone, one-line
// captions and the title and end cards. All of it uses the app's own design tokens.

/** Runs in the page (init script): a pointer that follows the mouse and a ring where it presses. */
function pointerOverlay(touch) {
  const install = () => {
    if (document.getElementById('media-pointer')) return;
    const style = document.createElement('style');
    style.textContent = `
      #media-pointer { position: fixed; z-index: 2147483647; left: 0; top: 0; width: 22px; height: 22px;
        pointer-events: none; transform: translate(-100px, -100px); transition: transform 40ms linear; }
      .media-ring { position: fixed; z-index: 2147483647; pointer-events: none; width: 36px; height: 36px;
        margin: -18px 0 0 -18px; border-radius: var(--radius-pill); border: 3px solid var(--color-accent);
        animation: media-ring 520ms ease-out forwards; }
      @keyframes media-ring { from { transform: scale(0.4); opacity: 0.9; } to { transform: scale(1.4); opacity: 0; } }`;
    document.head.append(style);
    if (!touch) {
      const pointer = document.createElement('div');
      pointer.id = 'media-pointer';
      pointer.innerHTML = `<svg viewBox="0 0 22 22" width="22" height="22" aria-hidden="true">
        <path d="M3 2 L3 18 L7.5 14 L10.5 20.5 L13.5 19 L10.5 12.8 L16.5 12.8 Z"
          fill="var(--color-text-primary)" stroke="var(--color-surface)" stroke-width="1.5" stroke-linejoin="round"/></svg>`;
      document.body.append(pointer);
      addEventListener(
        'mousemove',
        (event) => {
          pointer.style.transform = `translate(${event.clientX - 3}px, ${event.clientY - 2}px)`;
        },
        true,
      );
    }
    addEventListener(
      'pointerdown',
      (event) => {
        const ring = document.createElement('div');
        ring.className = 'media-ring';
        ring.style.left = `${event.clientX}px`;
        ring.style.top = `${event.clientY}px`;
        document.body.append(ring);
        setTimeout(() => ring.remove(), 600);
      },
      true,
    );
  };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', install);
  else install();
}

/** Shows a one-line caption at the bottom of the page (and notes it for the WebVTT file). */
async function caption(recording, text) {
  captions.push({ at: Date.now(), text });
  await recording.page.evaluate((line) => {
    let box = document.getElementById('media-caption');
    if (!box) {
      box = document.createElement('div');
      box.id = 'media-caption';
      box.setAttribute('aria-hidden', 'true');
      Object.assign(box.style, {
        position: 'fixed',
        zIndex: '2147483646',
        left: '50%',
        // Above the app's snack bar (bottom centre), which would otherwise cover it.
        bottom: 'calc(var(--space-16) + var(--space-8))',
        transform: 'translateX(-50%)',
        maxWidth: 'calc(100% - var(--space-12))',
        whiteSpace: 'nowrap',
        overflow: 'hidden',
        textOverflow: 'ellipsis',
        padding: 'var(--space-3) var(--space-5)',
        borderRadius: 'var(--radius-md)',
        border: '1px solid var(--color-border)',
        borderInlineStart: 'var(--space-1) solid var(--color-accent)',
        background: 'var(--color-surface-raised)',
        color: 'var(--color-text-primary)',
        boxShadow: 'var(--shadow-dialog)',
        font: 'var(--font-weight-medium) var(--text-lg) / var(--leading-lg) var(--font-ui)',
        pointerEvents: 'none',
        transition: 'opacity 200ms ease-out',
      });
      document.body.append(box);
    }
    box.style.opacity = '0';
    setTimeout(() => {
      box.textContent = line;
      box.style.opacity = '1';
    }, 200);
  }, text);
}

async function hideCaption(recording) {
  captions.push({ at: Date.now(), text: null });
  await recording.page.evaluate(() => {
    const box = document.getElementById('media-caption');
    if (box) box.style.opacity = '0';
  });
}

/** A full-screen card over the page (title and end), in the app's surface and type tokens. */
async function card(recording, { title, line }) {
  await recording.page.evaluate(
    ([heading, text]) => {
      document.getElementById('media-card')?.remove();
      const box = document.createElement('div');
      box.id = 'media-card';
      box.setAttribute('aria-hidden', 'true');
      Object.assign(box.style, {
        position: 'fixed',
        inset: '0',
        zIndex: '2147483645',
        display: 'flex',
        flexDirection: 'column',
        alignItems: 'center',
        justifyContent: 'center',
        gap: 'var(--space-4)',
        background: 'var(--color-surface-subtle)',
        color: 'var(--color-text-primary)',
        fontFamily: 'var(--font-ui)',
        transition: 'opacity 500ms ease-out',
      });
      const name = document.createElement('div');
      Object.assign(name.style, {
        font: 'var(--font-weight-semibold) calc(var(--text-2xl) * 2) / 1 var(--font-ui)',
        borderBottom: 'var(--space-1) solid var(--color-accent)',
        paddingBottom: 'var(--space-3)',
      });
      name.textContent = heading;
      const sub = document.createElement('div');
      Object.assign(sub.style, {
        font: 'var(--font-weight-regular) var(--text-xl) / var(--leading-xl) var(--font-ui)',
        color: 'var(--color-text-secondary)',
      });
      sub.textContent = text;
      box.append(name, sub);
      document.body.append(box);
    },
    [title, line],
  );
}

/** The check-in QR (the API's SVG) on a card over the page, as reception shows it to the guest. */
async function qrCard(recording, svg, line) {
  await recording.page.evaluate(
    ([markup, text]) => {
      document.getElementById('media-card')?.remove();
      const box = document.createElement('div');
      box.id = 'media-card';
      box.setAttribute('aria-hidden', 'true');
      Object.assign(box.style, {
        position: 'fixed',
        inset: '0',
        zIndex: '2147483645',
        display: 'flex',
        flexDirection: 'column',
        alignItems: 'center',
        justifyContent: 'center',
        gap: 'var(--space-4)',
        background: 'var(--color-surface-subtle)',
        color: 'var(--color-text-primary)',
        font: 'var(--font-weight-medium) var(--text-xl) / var(--leading-xl) var(--font-ui)',
        transition: 'opacity 500ms ease-out',
      });
      const code = document.createElement('div');
      Object.assign(code.style, {
        width: '280px',
        height: '280px',
        padding: 'var(--space-4)',
        background: 'var(--color-surface)',
        borderRadius: 'var(--radius-md)',
        boxShadow: 'var(--shadow-dialog)',
      });
      code.innerHTML = markup;
      code.querySelector('svg')?.setAttribute('width', '100%');
      code.querySelector('svg')?.setAttribute('height', '100%');
      const sub = document.createElement('div');
      sub.textContent = text;
      box.append(code, sub);
      document.body.append(box);
    },
    [svg, line],
  );
}

async function hideCard(recording) {
  await recording.page.evaluate(() => {
    const box = document.getElementById('media-card');
    if (box) box.style.opacity = '0';
    setTimeout(() => box?.remove(), 600);
  });
}

/** A ring around one element of the page (the room the viewer should watch), kept on it while the page moves. */
async function spotlight(recording, locator) {
  await locator.scrollIntoViewIfNeeded();
  await locator.evaluate((element) => {
    document.getElementById('media-spotlight')?.remove();
    const ring = document.createElement('div');
    ring.id = 'media-spotlight';
    ring.setAttribute('aria-hidden', 'true');
    Object.assign(ring.style, {
      position: 'fixed',
      zIndex: '2147483644',
      pointerEvents: 'none',
      borderRadius: 'var(--radius-md)',
      outline: 'var(--space-1) solid var(--color-accent)',
      outlineOffset: 'var(--space-1)',
    });
    document.body.append(ring);
    const follow = () => {
      if (!ring.isConnected) return;
      const box = element.getBoundingClientRect();
      Object.assign(ring.style, {
        left: `${box.left}px`,
        top: `${box.top}px`,
        width: `${box.width}px`,
        height: `${box.height}px`,
      });
      requestAnimationFrame(follow);
    };
    follow();
  });
}

/** Moves the pointer to the element the way a hand would, pauses, then clicks (phones: taps). */
async function press(recording, locator, { phone = false } = {}) {
  await expect(locator).toBeVisible();
  await expect(locator).toBeEnabled();
  await locator.scrollIntoViewIfNeeded();
  if (phone) {
    await sleep(350);
    await locator.tap();
    return;
  }
  const box = await locator.boundingBox();
  if (!box) throw new Error(`Nothing to click: ${locator}`);
  await recording.page.mouse.move(box.x + box.width / 2, box.y + box.height / 2, { steps: 18 });
  await sleep(300);
  await locator.click();
}

/** Types like a person (only where the flow needs text). */
async function type(locator, text) {
  await locator.click();
  await locator.pressSequentially(text, { delay: 45 });
}

// ---------------------------------------------------------------------------------------------------------------------
// The scenes. Each returns the part of its recording(s) that goes into the video: [start, end] on the wall clock.

async function commandCenter(sandbox) {
  const manager = await recordedPage(sandbox, 'Manager', { viewport: VIDEO, name: 'a-command-center' });
  await open(manager, '/command-center', 'Command Center');
  await card(manager, { title: PRODUCT_NAME, line: 'One live hotel: guests, staff and every department in one state' });
  await sleep(800);
  const start = Date.now();
  await sleep(2600);
  await hideCard(manager);
  await sleep(600);
  await caption(manager, 'Command Center: the whole hotel at a glance');
  const { page } = manager;
  await page.mouse.move(VIDEO.width * 0.3, VIDEO.height * 0.35, { steps: 25 });
  await sleep(1800);
  await page.mouse.move(VIDEO.width * 0.7, VIDEO.height * 0.55, { steps: 25 });
  await sleep(1500);
  // One room of the rack: every dimension is its own signal (and its own accessible name).
  const room = page.locator('hos-room-cell button[data-room]').nth(6);
  await expect(room).toBeVisible();
  const box = await room.boundingBox();
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2, { steps: 25 });
  await caption(manager, 'Occupancy, cleanliness and service state: separate signals per room');
  await sleep(3200);
  const end = Date.now();
  await finish(manager);
  return { kind: 'single', name: 'command-center', recording: manager, start, end };
}

async function liveSync(sandbox) {
  const board = await recordedPage(sandbox, 'Receptionist', { viewport: BOARD, name: 'b-board' });
  const phone = await recordedPage(sandbox, 'Housekeeper', { viewport: PHONE, phone: true, name: 'b-phone' });
  await open(board, '/room-board', 'Room Board');
  await expect(board.page.getByRole('status').filter({ hasText: 'Live' })).toBeVisible();
  await open(phone, '/housekeeping/my-tasks', 'My tasks');

  // The first room the housekeeper can work on: an open task to take, or one of theirs to start.
  const next = phone.page.getByRole('button', { name: /^(Take|Start) room / }).first();
  await expect(next).toBeVisible();
  const label = (await next.textContent())?.trim() ?? '';
  const room = /room (\S+)/i.exec((await next.getAttribute('aria-label')) ?? label)?.[1];
  if (!room) throw new Error(`No room number in the housekeeper's button "${label}".`);
  log(`live sync: room ${room}`);
  const cell = board.page.locator(`hos-room-cell button[data-room="${room}"]`);
  await expect(cell).toBeVisible();
  const before = await cell.getAttribute('data-cleanliness');
  await spotlight(board, cell);

  const start = Date.now();
  await caption(board, `Live sync: the housekeeper cleans room ${room} on the phone`);
  await sleep(3600);
  const take = phone.page.getByRole('button', { name: `Take room ${room}` });
  if (await take.isVisible()) {
    await press(phone, take, { phone: true });
    await sleep(2400);
  }
  await press(phone, phone.page.getByRole('button', { name: `Start room ${room}` }), { phone: true });
  await expect(cell).toHaveAttribute('data-cleanliness', 'Cleaning');
  await caption(board, 'The front desk board follows every tap, without a reload');
  await sleep(3600);
  await press(phone, phone.page.getByRole('button', { name: `Room ${room} is clean` }), { phone: true });
  await expect(cell).toHaveAttribute('data-cleanliness', /^(Clean|Inspected)$/);
  await expect(phone.page.locator(`[data-task-room="${room}"]`)).toHaveCount(0);
  await caption(board, `Room ${room} is clean: everyone sees it at once`);
  await sleep(4000);
  const end = Date.now();
  log(`live sync: room ${room} ${before} → ${await cell.getAttribute('data-cleanliness')}`);
  await finish(board, phone);
  return { kind: 'side-by-side', name: 'live-sync', left: board, right: phone, start, end };
}

/** The demo guest's stay (the one the simulator never touches): its check-in QR, link and room. */
async function demoGuest(sandbox) {
  const access = await demo(sandbox, 'POST', '/guest-access', {});
  log(`demo guest: room ${access.roomNumber}`);
  return access;
}

async function guestRequest(sandbox, access) {
  const room = access.roomNumber;
  const queue = await recordedPage(sandbox, 'MaintenanceSupervisor', { viewport: BOARD, name: 'b-queue' });
  const phone = await recordedGuest('b-phone');
  await open(queue, '/guest-requests', 'Guest requests');
  await phone.page.goto('about:blank');

  const start = Date.now();
  await qrCard(queue, access.qrSvg, `Room ${room}: the guest's check-in QR`);
  await caption(queue, 'The guest scans the check-in QR: their stay opens on the phone');
  await phone.page.goto(access.url);
  await expect(phone.page.getByTestId('guest-room')).toBeVisible();
  await sleep(2400);
  await hideCard(queue);
  await press(phone, phone.page.getByTestId('guest-requests-link'), { phone: true });
  await caption(queue, 'Something is broken: the guest tells the hotel in their own words');
  await sleep(900);
  await phone.page.locator('[data-category="MaintenanceIssue"]').check();
  await sleep(500);
  await type(phone.page.locator('#request-text'), 'The air conditioning is not working.');
  await press(phone, phone.page.getByTestId('send-request'), { phone: true });
  const mine = phone.page.locator('[data-request]').filter({ hasText: 'air conditioning' });
  await expect(mine.getByTestId('request-status')).toHaveText('Received');
  const queued = queue.page
    .getByRole('region', { name: /Open requests/ })
    .locator('[data-request]')
    .filter({ hasText: room });
  await expect(queued).toBeVisible();
  await spotlight(queue, queued);
  await caption(queue, 'Maintenance sees it at once, with its 30-minute SLA');
  await sleep(4200);
  const firstEnd = Date.now();

  // Half an hour passes in the hotel: the simulator runs the demo hotel's clock at 60×. The wait is not in the video.
  await hideCaption(queue);
  await demo(sandbox, 'POST', '/simulation', { scenario: 'room-service-evening', speed: 60 });
  await expect(queued.getByTestId('request-escalated')).toContainText(/Escalated/, { timeout: 150_000 });
  await demo(sandbox, 'DELETE', '/simulation');
  await spotlight(queue, queued);
  const secondStart = Date.now();
  await caption(queue, 'Half an hour later, nobody has acted: it escalates to the supervisor');
  await sleep(4600);
  const secondEnd = Date.now();
  await finish(queue, phone);
  return [
    { kind: 'side-by-side', name: 'guest-request', left: queue, right: phone, start, end: firstEnd },
    {
      kind: 'side-by-side',
      name: 'guest-request-escalated',
      left: queue,
      right: phone,
      start: secondStart,
      end: secondEnd,
    },
  ];
}

/** The demo guest's food allergy, recorded by reception (celery: the lentil soup of the template's menu contains it). */
async function recordAllergy(sandbox, room) {
  const desk = await switchRole(sandbox, 'Receptionist');
  const headers = { Authorization: `Bearer ${desk.accessToken}` };
  const stays = await api('GET', '/api/stays', { headers });
  const stay = stays.find((candidate) => candidate.roomNumber === room);
  if (!stay) throw new Error(`No stay in room ${room}.`);
  const guest = await api('GET', `/api/guests/by-reservation/${stay.reservationId}`, { headers });
  await api('POST', `/api/guests/${guest.id}/preferences`, {
    headers,
    body: { category: 'Allergy', allergyTag: 'Food', allergen: 'Celery', value: 'Celery — severe' },
  });
}

async function roomService(sandbox, first) {
  // A new QR for the same pinned stay (the guest scans it again later in the evening).
  const access = await demoGuest(sandbox);
  const room = access.roomNumber;
  if (room !== first.roomNumber) throw new Error(`The demo guest moved from room ${first.roomNumber} to ${room}.`);
  await recordAllergy(sandbox, room);
  const kitchen = await recordedPage(sandbox, 'Kitchen', { viewport: BOARD, name: 'c-kitchen' });
  const phone = await recordedGuest('c-phone');
  await open(kitchen, '/kitchen', 'Kitchen display');
  await phone.page.goto(access.url);
  await expect(phone.page.getByTestId('guest-room')).toBeVisible();

  const start = Date.now();
  await caption(kitchen, 'Room service: the guest orders from the menu on the phone');
  await press(phone, phone.page.getByTestId('guest-room-service-link'), { phone: true });
  await expect(phone.page.getByTestId('allergy-notice')).toBeVisible();
  const soup = phone.page.locator('[data-menu-item]').filter({ hasText: 'Red lentil soup' });
  await expect(soup.getByTestId('item-allergy-warning')).toContainText('celery');
  await soup.scrollIntoViewIfNeeded();
  await spotlight(phone, soup);
  await caption(kitchen, "Every dish shows its EU allergens; the guest's own allergy is marked");
  await sleep(3400);
  await press(phone, soup.getByTestId('add-item'), { phone: true });
  await sleep(700);
  await press(phone, phone.page.getByTestId('place-order'), { phone: true });
  await expect(phone.page.getByTestId('allergy-confirm')).toContainText('Red lentil soup');
  const posterAt = Date.now() + 900;
  await caption(kitchen, 'Before the order is sent, the guest confirms it on purpose');
  await sleep(3000);
  await press(phone, phone.page.getByTestId('order-anyway'), { phone: true });
  const mine = phone.page.locator('[data-order]').first();
  await expect(mine.getByTestId('order-status')).toHaveText('Sent to the kitchen');
  const ticket = kitchen.page.locator('[data-column="new"]').locator(`[data-ticket-room="${room}"]`);
  await expect(ticket).toBeVisible();
  await expect(ticket.getByTestId('ticket-allergies')).toContainText('Celery — severe');
  await spotlight(kitchen, ticket);
  await caption(kitchen, 'The kitchen display shows the ticket live: allergy in full, never the name');
  await sleep(3800);
  await press(kitchen, ticket.locator('[data-action="accept"]'));
  await expect(mine.getByTestId('order-status')).toHaveText('Accepted');
  await caption(kitchen, "Accepted: the guest's phone follows, without a reload");
  await sleep(3600);
  const end = Date.now();
  await finish(kitchen, phone);
  return {
    kind: 'side-by-side',
    name: 'room-service',
    left: kitchen,
    right: phone,
    start,
    end,
    poster: (posterAt - start) / 1000,
  };
}

async function endCard(sandbox) {
  const manager = await recordedPage(sandbox, 'Manager', { viewport: VIDEO, name: 'e-end' });
  await open(manager, '/command-center', 'Command Center');
  await card(manager, { title: PRODUCT_NAME, line: `Source-available on GitHub · ${PRODUCT_SITE}` });
  await sleep(900);
  const start = Date.now();
  await sleep(3600);
  const end = Date.now();
  await finish(manager);
  return { kind: 'single', name: 'end', recording: manager, start, end };
}

// ---------------------------------------------------------------------------------------------------------------------
// Encoding.

function ffmpeg(...args) {
  execFileSync(FFMPEG, ['-hide_banner', '-loglevel', 'error', '-y', ...args], { stdio: 'inherit' });
}

const seconds = (scene) => (scene.end - scene.start) / 1000;
const FADE = 0.35;

/** One scene as a near-lossless 1280 × 720 clip at 30 fps, faded in and out. */
function cut(scene) {
  const file = path.join(WORK, `${scene.name}.mp4`);
  const length = seconds(scene);
  const fades = `fade=t=in:st=0:d=${FADE},fade=t=out:st=${(length - FADE).toFixed(3)}:d=${FADE}`;
  const trim = (recording) =>
    `trim=start=${offset(recording, scene.start).toFixed(3)}:duration=${length.toFixed(3)},setpts=PTS-STARTPTS,fps=30`;
  if (scene.kind === 'single') {
    ffmpeg(
      '-i',
      scene.recording.file,
      '-vf',
      `${trim(scene.recording)},scale=${VIDEO.width}:${VIDEO.height},${fades},format=yuv420p`,
      '-an',
      '-c:v',
      'libx264',
      '-preset',
      'veryfast',
      '-crf',
      '12',
      file,
    );
  } else {
    ffmpeg(
      '-i',
      scene.left.file,
      '-i',
      scene.right.file,
      '-filter_complex',
      `[0:v]${trim(scene.left)},scale=${BOARD.width}:${BOARD.height}[l];` +
        `[1:v]${trim(scene.right)},scale=${PHONE.width}:${PHONE.height}[r];` +
        `[l][r]hstack=inputs=2,${fades},format=yuv420p[v]`,
      '-map',
      '[v]',
      '-an',
      '-c:v',
      'libx264',
      '-preset',
      'veryfast',
      '-crf',
      '12',
      file,
    );
  }
  return file;
}

/** The final MP4 (H.264, no audio, fast start): the lowest CRF that keeps it under the budget. */
function encodeVideo(clips, file) {
  const list = path.join(WORK, 'clips.txt');
  fs.writeFileSync(list, clips.map((clip) => `file '${clip.replace(/\\/g, '/')}'`).join('\n'));
  for (const crf of [20, 23, 26, 29, 32]) {
    ffmpeg(
      '-f',
      'concat',
      '-safe',
      '0',
      '-i',
      list,
      '-an',
      '-c:v',
      'libx264',
      '-preset',
      'slow',
      '-tune',
      'stillimage',
      '-crf',
      String(crf),
      '-profile:v',
      'high',
      '-pix_fmt',
      'yuv420p',
      '-movflags',
      '+faststart',
      file,
    );
    const size = fs.statSync(file).size;
    log(`video at CRF ${crf}: ${(size / MB).toFixed(2)} MB`);
    if (size < BUDGET.video) return;
  }
  throw new Error(`The video stays over ${BUDGET.video / MB} MB.`);
}

/** Clips one after the other as one near-lossless clip (the GIF of a scene in two parts). */
function join(files, name) {
  const list = path.join(WORK, `${name}.txt`);
  fs.writeFileSync(list, files.map((clip) => `file '${clip.replace(/\\/g, '/')}'`).join('\n'));
  const file = path.join(WORK, `${name}.mp4`);
  ffmpeg('-f', 'concat', '-safe', '0', '-i', list, '-c', 'copy', file);
  return file;
}

/** A GIF of one clip (looping, own palette): the largest width and frame rate that keep it under the budget. */
function encodeGif(clip, file) {
  for (const [width, fps] of [
    [960, 12],
    [880, 10],
    [800, 10],
    [720, 8],
    [640, 8],
  ]) {
    ffmpeg(
      '-i',
      clip,
      '-filter_complex',
      `fps=${fps},scale=${width}:-2:flags=lanczos,split[a][b];` +
        `[a]palettegen=max_colors=128:stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle`,
      '-loop',
      '0',
      file,
    );
    const size = fs.statSync(file).size;
    log(`${path.basename(file)} at ${width} px, ${fps} fps: ${(size / MB).toFixed(2)} MB`);
    if (size < BUDGET.gif) return;
  }
  throw new Error(`${path.basename(file)} stays over ${BUDGET.gif / MB} MB.`);
}

const vttTime = (value) => {
  const ms = Math.max(0, Math.round(value * 1000));
  const pad = (number, size = 2) => String(number).padStart(size, '0');
  return `${pad(Math.floor(ms / 3_600_000))}:${pad(Math.floor(ms / 60_000) % 60)}:${pad(Math.floor(ms / 1000) % 60)}.${pad(ms % 1000, 3)}`;
};

/** The captions shown in the video as a WebVTT file on the video's own time line. */
function writeCaptions(scenes, file) {
  const cues = [];
  let base = 0;
  for (const scene of scenes) {
    const inScene = captions.filter((entry) => entry.at >= scene.start - 250 && entry.at <= scene.end);
    inScene.forEach((entry, index) => {
      if (!entry.text) return;
      const from = base + Math.max(0, (entry.at - scene.start) / 1000) + 0.2;
      const next = inScene[index + 1];
      const to = base + (next ? (next.at - scene.start) / 1000 : seconds(scene) - FADE);
      if (to - from < 0.5) return;
      cues.push(`${vttTime(from)} --> ${vttTime(to)}\n${entry.text}`);
    });
    base += seconds(scene);
  }
  fs.writeFileSync(file, `WEBVTT\n\n${cues.join('\n\n')}\n`);
}

// ---------------------------------------------------------------------------------------------------------------------

let failed = false;
try {
  log(`Demo environment at ${BASE}, raw recordings in ${WORK}`);
  fs.mkdirSync(WORK, { recursive: true });
  const sandbox = await createSandbox();
  log(`sandbox ${sandbox.hotel?.name ?? ''} until ${sandbox.expiresAt}`);

  const access = await demoGuest(sandbox);
  const scenes = [];
  for (const scene of [commandCenter, guestRequest, roomService, liveSync, endCard]) {
    log(`scene ${scene.name}…`);
    // A scene may give several parts of its recordings (the guest request: before and after the cut-out wait).
    for (const recorded of [await scene(sandbox, access)].flat()) {
      log(`scene ${recorded.name}: ${seconds(recorded).toFixed(1)} s`);
      scenes.push(recorded);
    }
  }
  const total = scenes.reduce((sum, scene) => sum + seconds(scene), 0);
  log(`total ${total.toFixed(1)} s`);
  if (total < 50 || total > 100) throw new Error(`The video would be ${total.toFixed(1)} s long (expected 60–90 s).`);

  const clips = scenes.map((scene) => ({ scene, file: cut(scene) }));
  const staged = path.join(WORK, 'out');
  fs.mkdirSync(staged, { recursive: true });
  encodeVideo(
    clips.map((clip) => clip.file),
    path.join(staged, `${NAME}.mp4`),
  );
  const posterClip = clips.find((clip) => clip.scene.poster !== undefined);
  ffmpeg(
    '-ss',
    String(posterClip.scene.poster),
    '-i',
    posterClip.file,
    '-frames:v',
    '1',
    '-q:v',
    '3',
    path.join(staged, `${NAME}-poster.jpg`),
  );
  writeCaptions(scenes, path.join(staged, `${NAME}.en.vtt`));
  // For review only (not committed): one frame every 3 s of the final video.
  ffmpeg(
    '-i',
    path.join(staged, `${NAME}.mp4`),
    '-vf',
    'fps=1/3,scale=640:-2,tile=4x7',
    '-frames:v',
    '1',
    '-q:v',
    '4',
    path.join(WORK, 'contact-sheet.jpg'),
  );
  const clipOf = (name) => clips.find((clip) => clip.scene.name === name).file;
  encodeGif(
    join([clipOf('guest-request'), clipOf('guest-request-escalated')], 'guest-request-joined'),
    path.join(staged, 'guest-request.gif'),
  );
  for (const name of ['room-service', 'live-sync']) {
    encodeGif(clipOf(name), path.join(staged, `${name}.gif`));
  }

  // Only now, with every scene recorded and every budget met, the files replace what OUT had.
  fs.mkdirSync(OUT, { recursive: true });
  for (const file of fs.readdirSync(staged)) {
    fs.copyFileSync(path.join(staged, file), path.join(OUT, file));
    log(`wrote ${path.join(OUT, file)} (${(fs.statSync(path.join(OUT, file)).size / MB).toFixed(2)} MB)`);
  }
} catch (error) {
  failed = true;
  console.error(`[media] FAILED: ${error instanceof Error ? (error.stack ?? error.message) : String(error)}`);
  // What the page showed when it failed, next to the raw recordings (uploaded by the workflow).
  for (const recording of recordings) {
    if (!recording.page.isClosed()) {
      await recording.page
        .screenshot({ path: path.join(WORK, `failure-${recording.name}.png`) })
        .catch(() => undefined);
    }
  }
} finally {
  await browser.close().catch(() => undefined);
}
process.exit(failed ? 1 : 0);
