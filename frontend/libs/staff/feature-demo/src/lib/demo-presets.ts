import type { DemoRole } from '@hos/shared/auth';

/** One panel of the demo shell: the staff app signed in as a role, opened on a page. */
export interface DemoPanelSpec {
  readonly role: DemoRole;
  readonly path: string;
  /** Translation key of what to watch in this panel. */
  readonly hintKey: string;
  /** Shown at a phone's width (the housekeeper works on a phone). */
  readonly phone?: boolean;
}

export interface DemoPreset {
  readonly id: 'checkout-housekeeping' | 'ooo-conflict';
  readonly titleKey: string;
  readonly panels: readonly DemoPanelSpec[];
}

/** The first preset, shown when the shell opens: a departure ripples to housekeeping and the board. */
export const CHECKOUT_HOUSEKEEPING: DemoPreset = {
  id: 'checkout-housekeeping',
  titleKey: 'demo.presets.checkoutHousekeeping',
  panels: [
    { role: 'Receptionist', path: '/front-desk', hintKey: 'demo.hints.checkOut' },
    { role: 'Housekeeper', path: '/housekeeping/my-tasks', hintKey: 'demo.hints.phone', phone: true },
    { role: 'Manager', path: '/room-board', hintKey: 'demo.hints.board' },
  ],
};

/** A room taken out of order turns a booked arrival into a conflict at the front desk. */
export const OOO_CONFLICT: DemoPreset = {
  id: 'ooo-conflict',
  titleKey: 'demo.presets.oooConflict',
  panels: [
    { role: 'Manager', path: '/maintenance/rooms', hintKey: 'demo.hints.block' },
    { role: 'Receptionist', path: '/front-desk', hintKey: 'demo.hints.conflict' },
    { role: 'Technician', path: '/maintenance/work-orders', hintKey: 'demo.hints.workOrders' },
  ],
};

/** The v0.1 presets (demo-and-simulation.md §4). */
export const DEMO_PRESETS: readonly DemoPreset[] = [CHECKOUT_HOUSEKEEPING, OOO_CONFLICT];

/** Where each role starts when the role bar shows it alone. */
export const ROLE_HOME: Readonly<Record<DemoRole, DemoPanelSpec>> = {
  Receptionist: { role: 'Receptionist', path: '/front-desk', hintKey: 'demo.hints.receptionist' },
  FrontOfficeManager: { role: 'FrontOfficeManager', path: '/night-audit', hintKey: 'demo.hints.frontOffice' },
  Housekeeper: { role: 'Housekeeper', path: '/housekeeping/my-tasks', hintKey: 'demo.hints.housekeeper', phone: true },
  Technician: { role: 'Technician', path: '/maintenance/work-orders', hintKey: 'demo.hints.technician' },
  Manager: { role: 'Manager', path: '/command-center', hintKey: 'demo.hints.manager' },
};
