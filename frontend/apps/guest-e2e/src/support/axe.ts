import AxeBuilder from '@axe-core/playwright';
import { expect, Page, TestInfo } from '@playwright/test';

/** Impacts that fail the build (definition-of-done.md: no axe violations of severity "serious" or higher). */
const BLOCKING_IMPACTS = new Set(['serious', 'critical']);

/** Viewports of the accessibility matrix: the desktop design width and the narrowest supported phone. */
export const A11Y_VIEWPORTS = [
  { name: '1440', size: { width: 1440, height: 900 } },
  { name: '360', size: { width: 360, height: 800 } },
] as const;

export const A11Y_THEMES = ['light', 'dark'] as const;
export type A11yTheme = (typeof A11Y_THEMES)[number];

export interface A11yCheckOptions {
  /**
   * `serious` (default): violations of impact serious or critical fail, lesser ones are annotated. `any`: every
   * violation fails, also moderate and minor ones such as a skipped heading level (the public landing page).
   */
  readonly fail?: 'serious' | 'any';
}

/**
 * Runs axe-core (WCAG 2.0/2.1/2.2 A + AA and best practices) on the current page and fails when a violation of
 * impact "serious" or "critical" is found (with `fail: 'any'`, any violation). The complete result is attached to the
 * test report; lesser violations are reported as an annotation so they stay visible without breaking CI.
 */
export async function expectNoSeriousA11yViolations(
  page: Page,
  testInfo: TestInfo,
  label: string,
  options: A11yCheckOptions = {},
): Promise<void> {
  const blocks = (impact: string | null | undefined) => options.fail === 'any' || BLOCKING_IMPACTS.has(impact ?? '');
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa', 'best-practice'])
    .analyze();

  await testInfo.attach(`axe ${label}`, {
    body: JSON.stringify(results.violations, null, 2),
    contentType: 'application/json',
  });

  const minor = results.violations.filter((violation) => !blocks(violation.impact));
  if (minor.length > 0) {
    testInfo.annotations.push({
      type: 'axe (minor)',
      description: `${label}: ${minor.map((violation) => `${violation.id} (${violation.impact})`).join(', ')}`,
    });
  }

  const blocking = results.violations
    .filter((violation) => blocks(violation.impact))
    .map((violation) => ({
      rule: violation.id,
      impact: violation.impact,
      help: violation.help,
      targets: violation.nodes.slice(0, 5).map((node) => node.target.join(' ')),
    }));
  expect(blocking, `serious accessibility violations on ${label}`).toEqual([]);
}
