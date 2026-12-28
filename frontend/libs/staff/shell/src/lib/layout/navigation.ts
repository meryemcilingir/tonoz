import type { IconName } from '@hos/shared/design-tokens';

/**
 * Sidebar navigation of the staff shell (design: docs/design/05-command-center-light.png). Only pages that exist are
 * listed (owner, 2026-12-14): each new page adds one line here, with the permission that guards its route, so the
 * menu never shows a page the user cannot open. Labels are translation keys; icons follow design-tokens.md §3.
 */
export interface NavItem {
  readonly path: string;
  readonly label: string;
  readonly icon: IconName;
  /** Permission required to see the item (the route guard and the API enforce it again). */
  readonly permission?: string;
  /** Alternatively: any one of these permissions (pages shared by executing staff and their supervisors). */
  readonly anyOf?: readonly string[];
  /** Match the path exactly (for the root page). */
  readonly exact?: boolean;
  /** The page shows one property's data: hidden at organisation level (no property selected). */
  readonly requiresProperty?: boolean;
}

export interface NavSection {
  readonly label: string;
  readonly items: readonly NavItem[];
}

export const NAVIGATION: readonly NavSection[] = [
  {
    label: 'nav.sections.operations',
    items: [
      { path: '/command-center', label: 'nav.commandCenter', icon: 'space_dashboard', exact: true },
      {
        path: '/room-board',
        label: 'nav.roomBoard',
        icon: 'meeting_room',
        permission: 'hk.board.view',
        requiresProperty: true,
      },
      {
        path: '/guest-requests',
        label: 'nav.guestRequests',
        icon: 'room_service',
        permission: 'requests.manage',
        requiresProperty: true,
      },
      {
        path: '/guests',
        label: 'nav.guests',
        icon: 'badge',
        permission: 'guests.view',
        requiresProperty: true,
      },
      {
        path: '/ops-timeline',
        label: 'nav.opsTimeline',
        icon: 'timeline',
        permission: 'timeline.view',
        requiresProperty: true,
      },
    ],
  },
  {
    label: 'nav.sections.frontDesk',
    items: [
      {
        path: '/front-desk',
        label: 'nav.frontDesk',
        icon: 'concierge',
        permission: 'reservations.view',
        requiresProperty: true,
      },
      {
        path: '/reservations',
        label: 'nav.reservations',
        icon: 'mobile_ticket',
        permission: 'reservations.view',
        requiresProperty: true,
      },
      {
        path: '/availability',
        label: 'nav.availability',
        icon: 'calendar_month',
        permission: 'reservations.view',
        requiresProperty: true,
      },
      {
        path: '/night-audit',
        label: 'nav.nightAudit',
        icon: 'fact_check',
        permission: 'night-audit.run',
        requiresProperty: true,
      },
      {
        path: '/late-charges',
        label: 'nav.lateCharges',
        icon: 'receipt_long',
        permission: 'payments.record',
        requiresProperty: true,
      },
    ],
  },
  {
    label: 'nav.sections.dining',
    items: [
      { path: '/kitchen', label: 'nav.kitchen', icon: 'skillet', permission: 'orders.prepare', requiresProperty: true },
      {
        path: '/runner',
        label: 'nav.runner',
        icon: 'restaurant',
        permission: 'orders.deliver',
        requiresProperty: true,
      },
      {
        path: '/dining/report',
        label: 'nav.fbReport',
        icon: 'monitoring',
        permission: 'menu.manage',
        requiresProperty: true,
      },
      {
        path: '/dining/menu',
        label: 'nav.menu',
        icon: 'restaurant_menu',
        permission: 'menu.manage',
        requiresProperty: true,
      },
      {
        path: '/dining/stock',
        label: 'nav.stock',
        icon: 'inventory_2',
        permission: 'stock.manage',
        requiresProperty: true,
      },
      {
        path: '/dining/losses',
        label: 'nav.losses',
        icon: 'savings',
        permission: 'menu.manage',
        requiresProperty: true,
      },
    ],
  },
  {
    label: 'nav.sections.concierge',
    items: [
      {
        path: '/recovery',
        label: 'nav.recovery',
        icon: 'crisis_alert',
        permission: 'recovery.cases.manage',
        requiresProperty: true,
      },
      {
        path: '/concierge/approvals',
        label: 'nav.conciergeApprovals',
        icon: 'pending_actions',
        permission: 'folio.post-charge',
        requiresProperty: true,
      },
      {
        path: '/concierge/log',
        label: 'nav.conciergeLog',
        icon: 'forum',
        permission: 'concierge.logs.view',
        requiresProperty: true,
      },
      {
        path: '/concierge/knowledge',
        label: 'nav.conciergeKnowledge',
        icon: 'menu_book',
        permission: 'concierge.configure',
        requiresProperty: true,
      },
      {
        path: '/concierge/settings',
        label: 'nav.conciergeSettings',
        icon: 'smart_toy',
        permission: 'concierge.configure',
        requiresProperty: true,
      },
      {
        path: '/recovery/settings',
        label: 'nav.recoverySettings',
        icon: 'tune',
        permission: 'sla.policies.manage',
        requiresProperty: true,
      },
    ],
  },
  {
    label: 'nav.sections.housekeeping',
    items: [
      {
        path: '/housekeeping/my-tasks',
        label: 'nav.myTasks',
        icon: 'assignment',
        permission: 'hk.tasks.execute',
        requiresProperty: true,
      },
      {
        path: '/housekeeping/tasks',
        label: 'nav.housekeepingTasks',
        icon: 'cleaning_services',
        permission: 'hk.tasks.assign',
        requiresProperty: true,
      },
    ],
  },
  {
    label: 'nav.sections.maintenance',
    items: [
      {
        path: '/maintenance/work-orders',
        label: 'nav.workOrders',
        icon: 'handyman',
        anyOf: ['workorders.execute', 'workorders.assign'],
        requiresProperty: true,
      },
      {
        path: '/maintenance/rooms',
        label: 'nav.roomBlocks',
        icon: 'block',
        permission: 'rooms.set-ooo',
        requiresProperty: true,
      },
    ],
  },
  {
    label: 'nav.sections.team',
    items: [
      {
        path: '/handovers',
        label: 'nav.handovers',
        icon: 'swap_horiz',
        permission: 'handover.view',
        requiresProperty: true,
      },
      {
        path: '/notifications',
        label: 'nav.notifications',
        icon: 'notifications',
        permission: 'notifications.view',
        requiresProperty: true,
      },
      { path: '/staff', label: 'nav.staff', icon: 'group', permission: 'staff.invite', requiresProperty: true },
    ],
  },
  {
    label: 'nav.sections.automation',
    items: [
      {
        path: '/automations',
        label: 'nav.automations',
        icon: 'bolt',
        permission: 'automations.manage',
        requiresProperty: true,
      },
      {
        path: '/automations/executions',
        label: 'nav.automationHistory',
        icon: 'history',
        permission: 'automations.manage',
        requiresProperty: true,
      },
    ],
  },
  {
    label: 'nav.sections.settings',
    items: [
      {
        path: '/settings/requests',
        label: 'nav.requestSettings',
        icon: 'alt_route',
        permission: 'sla.view',
        requiresProperty: true,
      },
      {
        path: '/settings/rooms',
        label: 'nav.rooms',
        icon: 'qr_code_2',
        permission: 'property.setup.manage',
        requiresProperty: true,
      },
      {
        path: '/settings/features',
        label: 'nav.featureFlags',
        icon: 'toggle_on',
        permission: 'property.setup.manage',
        requiresProperty: true,
      },
      {
        path: '/settings/data',
        label: 'nav.dataTransfer',
        icon: 'swap_vert',
        anyOf: ['property.setup.manage', 'rates.manage', 'guests.export'],
        requiresProperty: true,
      },
    ],
  },
];

/** The sections and items a user with `permissions` may see in the context; empty sections are dropped. */
export function visibleNavigation(
  permissions: ReadonlySet<string>,
  hasProperty: boolean,
  sections = NAVIGATION,
): NavSection[] {
  return sections
    .map((section) => ({
      ...section,
      items: section.items.filter(
        (item) =>
          (!item.permission || permissions.has(item.permission)) &&
          (!item.anyOf || item.anyOf.some((permission) => permissions.has(permission))) &&
          (!item.requiresProperty || hasProperty),
      ),
    }))
    .filter((section) => section.items.length > 0);
}
