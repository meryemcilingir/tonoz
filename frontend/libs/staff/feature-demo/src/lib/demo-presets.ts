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
  readonly id:
    | 'checkout-housekeeping'
    | 'ooo-conflict'
    | 'guest-requests'
    | 'room-service'
    | 'shift-handover'
    | 'ai-concierge';
  readonly titleKey: string;
  readonly panels: readonly DemoPanelSpec[];
  /** The Hotel Day Simulator scenario that shows this preset at work (task 3.12). */
  readonly scenario: string;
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
  scenario: 'busy-morning',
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
  scenario: 'broken-ac',
};

/** v0.2 (task 3.12): a guest's request reaches the queue, housekeeping does it, the timeline tells the story. */
export const GUEST_REQUESTS: DemoPreset = {
  id: 'guest-requests',
  titleKey: 'demo.presets.guestRequests',
  panels: [
    { role: 'Receptionist', path: '/guest-requests', hintKey: 'demo.hints.requestQueue' },
    { role: 'Housekeeper', path: '/housekeeping/my-tasks', hintKey: 'demo.hints.requestTask', phone: true },
    { role: 'Manager', path: '/ops-timeline', hintKey: 'demo.hints.timeline' },
  ],
  scenario: 'busy-morning',
};

/** v0.2: an order goes from the kitchen display to the runner and onto the bill. */
export const ROOM_SERVICE: DemoPreset = {
  id: 'room-service',
  titleKey: 'demo.presets.roomService',
  panels: [
    { role: 'Kitchen', path: '/kitchen', hintKey: 'demo.hints.kitchen' },
    { role: 'Runner', path: '/runner', hintKey: 'demo.hints.runner', phone: true },
    { role: 'FoodAndBeverageManager', path: '/dining/report', hintKey: 'demo.hints.fbReport' },
  ],
  scenario: 'room-service-evening',
};

/** v0.2: the outgoing shift hands over what is open; a manager approves it, once. */
export const SHIFT_HANDOVER: DemoPreset = {
  id: 'shift-handover',
  titleKey: 'demo.presets.shiftHandover',
  panels: [
    { role: 'Receptionist', path: '/handovers', hintKey: 'demo.hints.handoverPrepare' },
    { role: 'FrontOfficeManager', path: '/handovers', hintKey: 'demo.hints.handoverApprove' },
    { role: 'Manager', path: '/notifications', hintKey: 'demo.hints.notifications' },
  ],
  scenario: 'busy-morning',
};

/**
 * v0.3 (task 4.8): a guest orders in the concierge chat; only their tap on Confirm sends it to the kitchen, and the
 * manager reads in the concierge log what the AI saw and did.
 */
export const AI_CONCIERGE: DemoPreset = {
  id: 'ai-concierge',
  titleKey: 'demo.presets.aiConcierge',
  panels: [
    { role: 'Kitchen', path: '/kitchen', hintKey: 'demo.hints.conciergeKitchen' },
    { role: 'Receptionist', path: '/guest-requests', hintKey: 'demo.hints.conciergeReception' },
    { role: 'Manager', path: '/concierge/log', hintKey: 'demo.hints.conciergeLog' },
  ],
  scenario: 'concierge-at-work',
};

/** The presets (demo-and-simulation.md §4): the v0.1 pair, the v0.2 guest-experience ones and the v0.3 concierge. */
export const DEMO_PRESETS: readonly DemoPreset[] = [
  CHECKOUT_HOUSEKEEPING,
  OOO_CONFLICT,
  GUEST_REQUESTS,
  ROOM_SERVICE,
  SHIFT_HANDOVER,
  AI_CONCIERGE,
];

/** Where each role starts when the role bar shows it alone. */
export const ROLE_HOME: Readonly<Record<DemoRole, DemoPanelSpec>> = {
  Receptionist: { role: 'Receptionist', path: '/front-desk', hintKey: 'demo.hints.receptionist' },
  FrontOfficeManager: { role: 'FrontOfficeManager', path: '/night-audit', hintKey: 'demo.hints.frontOffice' },
  Housekeeper: { role: 'Housekeeper', path: '/housekeeping/my-tasks', hintKey: 'demo.hints.housekeeper', phone: true },
  HousekeepingSupervisor: {
    role: 'HousekeepingSupervisor',
    path: '/housekeeping/tasks',
    hintKey: 'demo.hints.housekeepingSupervisor',
  },
  Technician: { role: 'Technician', path: '/maintenance/work-orders', hintKey: 'demo.hints.technician' },
  Kitchen: { role: 'Kitchen', path: '/kitchen', hintKey: 'demo.hints.kitchen' },
  Runner: { role: 'Runner', path: '/runner', hintKey: 'demo.hints.runner', phone: true },
  FoodAndBeverageManager: { role: 'FoodAndBeverageManager', path: '/dining/menu', hintKey: 'demo.hints.menu' },
  Manager: { role: 'Manager', path: '/command-center', hintKey: 'demo.hints.manager' },
};
