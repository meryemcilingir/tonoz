#!/usr/bin/env node
// Local E2E on a clean stack, one command (`npm run e2e:clean` in frontend/, or `node scripts/e2e-clean.mjs`):
// a separate Docker Compose project ("hospitality-os-e2e", its own volume and ports) is created from scratch — new
// database, demo seed for today —, Playwright runs against it, and the project is removed again. The suite therefore
// never sees the leftovers of earlier runs (guests, stays, sold-out nights, sandboxes), and the development stack on the
// usual ports keeps running untouched.
//
// Options: --keep leaves the E2E stack running afterwards (to look at it on http://localhost:54200); every other
// argument goes to Playwright, e.g. `npm run e2e:clean -- --grep F-2`.
import { spawnSync } from 'node:child_process';
import { existsSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const args = process.argv.slice(2);
const keep = args.includes('--keep');
const playwrightArgs = args.filter((arg) => arg !== '--keep');

if (!existsSync(join(root, '.env'))) {
  console.error('Missing .env in the repository root: copy .env.example to .env first (see README).');
  process.exit(1);
}

// Compose reads these from the environment before .env; the helpers in apps/staff-e2e (psql, re-seed) call
// `docker compose` too and inherit the project name, so they reach this stack's database.
const ports = {
  STAFF_HOST_PORT: '54200',
  API_HOST_PORT: '58080',
  POSTGRES_HOST_PORT: '55432',
  DASHBOARD_HOST_PORT: '58888',
  OTLP_HOST_PORT: '54317',
  MAILPIT_HOST_PORT: '58025',
};
const env = { ...process.env, COMPOSE_PROJECT_NAME: 'hospitality-os-e2e', ...ports };

const run = (command, commandArgs, cwd = root, extraEnv = {}) => {
  console.log(`\n> ${command} ${commandArgs.join(' ')}`);
  const result = spawnSync(command, commandArgs, {
    cwd,
    env: { ...env, ...extraEnv },
    stdio: 'inherit',
    // npx is a script on Windows (npx.cmd) and needs a shell there.
    shell: process.platform === 'win32' && command === 'npx',
  });
  return result.status ?? 1;
};
const compose = (...composeArgs) => run('docker', ['compose', ...composeArgs]);

let status = compose('down', '--volumes', '--remove-orphans');
if (status === 0) {
  // A fresh volume: roles, migrations and the demo seed (30 days of history up to today) as in CI.
  status = compose('up', '--detach', '--wait', '--build');
}

if (status === 0) {
  status = run('npx', ['nx', 'e2e', 'staff-e2e', '--skip-nx-cache', ...playwrightArgs], join(root, 'frontend'), {
    // The stack was seeded on start; the global setup must not seed it again.
    HOS_E2E_SEED: '0',
    BASE_URL: `http://localhost:${ports.STAFF_HOST_PORT}`,
    MAILPIT_URL: `http://localhost:${ports.MAILPIT_HOST_PORT}`,
  });
} else {
  compose('logs', '--no-color', '--tail=80');
}

if (keep) {
  console.log(`\nE2E stack left running on http://localhost:${ports.STAFF_HOST_PORT} (project hospitality-os-e2e).`);
  console.log('Remove it with: docker compose -p hospitality-os-e2e down --volumes');
} else {
  compose('down', '--volumes', '--remove-orphans');
}

process.exit(status);
