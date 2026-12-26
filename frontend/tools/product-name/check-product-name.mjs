// The user-visible product name lives in one frontend file: libs/shared/util/src/lib/product.ts (PRODUCT_NAME).
// This check reads the current name from there and fails when the literal appears in any other file under apps/ or
// libs/, so a rename is a one-line change. Runs with `nx lint shared-util` (and therefore in CI's `run-many -t lint`).
// Not checked: Markdown (docs keep the name, see the PR that added this check) and the generated OpenAPI contract
// (libs/shared/api-client/openapi.json, whose title comes from the backend's single source, Product:Name), and the
// staff E2E brand test (apps/staff-e2e/src/sign-in-flow.spec.ts), which pins the chosen name on purpose.
import { readdirSync, readFileSync } from 'node:fs';
import { join, relative, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

const workspace = join(fileURLToPath(new URL('.', import.meta.url)), '..', '..');
const singleSource = join('libs', 'shared', 'util', 'src', 'lib', 'product.ts');
const skippedDirectories = new Set([
  'node_modules',
  'dist',
  'out-tsc',
  '.angular',
  'test-results',
  'playwright-report',
]);
// Written from the single source before every build, git-ignored: the landing page's robots.txt and sitemap.xml
// (tools/landing/write-seo-files.mjs, PRODUCT_SITE_URL) and the guest app's manifest (tools/guest/write-manifest.mjs,
// PRODUCT_NAME).
const skippedPaths = [join('apps', 'landing', 'generated'), join('apps', 'guest', 'generated')];
const skippedFiles = new Set([
  singleSource,
  join('libs', 'shared', 'api-client', 'openapi.json'),
  join('apps', 'staff-e2e', 'src', 'sign-in-flow.spec.ts'),
]);
const binaryExtensions = /\.(png|jpe?g|gif|webp|ico|woff2?|ttf|otf|eot|pdf|zip)$/i;

const match = /export const PRODUCT_NAME = '([^']+)';/.exec(readFileSync(join(workspace, singleSource), 'utf8'));
if (!match) {
  console.error(`check-product-name: PRODUCT_NAME not found in ${singleSource}.`);
  process.exit(1);
}
const name = match[1];
const pattern = new RegExp(name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'), 'i');

function* files(directory) {
  for (const entry of readdirSync(directory, { withFileTypes: true })) {
    const path = join(directory, entry.name);
    if (entry.isDirectory()) {
      if (!skippedDirectories.has(entry.name)) yield* files(path);
    } else if (entry.isFile()) {
      yield path;
    }
  }
}

const offenders = [];
for (const root of ['apps', 'libs']) {
  for (const path of files(join(workspace, root))) {
    const file = relative(workspace, path);
    if (skippedFiles.has(file) || file.endsWith('.md') || binaryExtensions.test(file)) continue;
    if (skippedPaths.some((path) => file.startsWith(path + sep))) continue;
    const lines = readFileSync(path, 'utf8').split('\n');
    lines.forEach((line, index) => {
      if (pattern.test(line)) offenders.push(`  ${file.split(sep).join('/')}:${index + 1}: ${line.trim()}`);
    });
  }
}

if (offenders.length > 0) {
  console.error(
    `The product name "${name}" is hard-coded outside ${singleSource.split(sep).join('/')}.\n` +
      `Use PRODUCT_NAME / productTitle() from @hos/shared/util (or a route title without the name) instead:\n` +
      offenders.join('\n'),
  );
  process.exit(1);
}
console.log(`check-product-name: "${name}" appears only in its single source.`);
