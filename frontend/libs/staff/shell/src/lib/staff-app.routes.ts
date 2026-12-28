import { Routes } from '@angular/router';
import { anonymousGuard, authGuard, contextSelectedGuard, permissionGuard, anyPermissionGuard } from '@hos/shared/auth';
import { provideUi } from '@hos/shared/ui';
import { demoRoutes } from '@hos/staff/feature-demo';
import { frontDeskRoutes } from '@hos/staff/feature-front-desk';
import { housekeepingRoutes } from '@hos/staff/feature-housekeeping';
import { maintenanceRoutes } from '@hos/staff/feature-maintenance';
import { operationsRoutes } from '@hos/staff/feature-operations';

/**
 * The staff app's pages, loaded lazily by {@link staffShellRoutes} under one parent that provides the component
 * library's defaults (`provideUi`, kept out of the initial bundle). Feature pages are lazy children of the layout
 * (operations: 2.5, 2.6; front desk: 1.13; housekeeping: 2.2; maintenance: 2.4).
 */
export const staffAppRoutes: Routes = [
  {
    path: '',
    providers: [provideUi()],
    children: [
      {
        path: 'login',
        canActivate: [anonymousGuard],
        loadComponent: () => import('./login/login.page').then((m) => m.LoginPage),
      },
      // Forgot password and invitations (task 3.8): links from e-mails, with or without a session.
      {
        path: 'forgot-password',
        canActivate: [anonymousGuard],
        loadComponent: () => import('./account/forgot-password.page').then((m) => m.ForgotPasswordPage),
      },
      {
        path: 'reset-password',
        loadComponent: () => import('./account/reset-password.page').then((m) => m.ResetPasswordPage),
      },
      {
        path: 'accept-invitation',
        loadComponent: () => import('./account/accept-invitation.page').then((m) => m.AcceptInvitationPage),
      },
      // The public demo (tasks 2.10, 2.11): no staff session, its own full-screen shell.
      ...demoRoutes,
      {
        path: 'select-property',
        canActivate: [authGuard],
        loadComponent: () => import('./select-property/select-property.page').then((m) => m.SelectPropertyPage),
      },
      {
        path: '',
        canActivate: [authGuard, contextSelectedGuard],
        loadComponent: () => import('./layout/shell-layout.component').then((m) => m.ShellLayoutComponent),
        children: [
          // The staff home; `/` itself is the public landing page when nginx serves the site (task 2.13).
          { path: '', pathMatch: 'full', redirectTo: 'command-center' },
          ...operationsRoutes,
          ...frontDeskRoutes,
          ...housekeepingRoutes,
          ...maintenanceRoutes,
          {
            path: 'staff',
            canActivate: [permissionGuard('staff.invite')],
            loadComponent: () => import('./staff/staff.page').then((m) => m.StaffPage),
          },
          // Guest requests (task 3.3): the queue of all departments with SLA countdowns, live.
          {
            path: 'guest-requests',
            canActivate: [permissionGuard('requests.manage')],
            loadComponent: () => import('./guest-requests/guest-requests.page').then((m) => m.GuestRequestsPage),
          },
          // Dining (task 3.4): the kitchen display and the runner list, live.
          {
            path: 'kitchen',
            canActivate: [permissionGuard('orders.prepare')],
            loadComponent: () => import('./dining/kitchen.page').then((m) => m.KitchenPage),
          },
          {
            path: 'runner',
            canActivate: [permissionGuard('orders.deliver')],
            loadComponent: () => import('./dining/runner.page').then((m) => m.RunnerPage),
          },
          // The F&B report (task 3.5): unbilled losses, late room-service charges, cancelling a delivered order.
          {
            path: 'dining/report',
            canActivate: [permissionGuard('menu.manage')],
            loadComponent: () => import('./dining/fb-report.page').then((m) => m.FbReportPage),
          },
          // Menu, stock and losses (task 3.12).
          {
            path: 'dining/menu',
            canActivate: [permissionGuard('menu.manage')],
            loadComponent: () => import('./dining/menu.page').then((m) => m.MenuPage),
          },
          {
            path: 'dining/stock',
            canActivate: [permissionGuard('stock.manage')],
            loadComponent: () => import('./dining/stock.page').then((m) => m.StockPage),
          },
          {
            path: 'dining/losses',
            canActivate: [permissionGuard('menu.manage')],
            loadComponent: () => import('./dining/losses.page').then((m) => m.LossesPage),
          },
          // Settings (task 3.12): request SLA and routing, rooms and their QR cards.
          {
            path: 'settings/requests',
            canActivate: [permissionGuard('sla.view')],
            loadComponent: () => import('./settings/request-policies.page').then((m) => m.RequestPoliciesPage),
          },
          {
            path: 'settings/rooms',
            canActivate: [permissionGuard('property.setup.manage')],
            loadComponent: () => import('./settings/rooms.page').then((m) => m.RoomsPage),
          },
          // The concierge (tasks 4.3, 4.6): the manager log, its knowledge base and settings, chat orders to approve.
          {
            path: 'concierge/log',
            canActivate: [permissionGuard('concierge.logs.view')],
            loadComponent: () => import('./concierge/concierge-log.page').then((m) => m.ConciergeLogPage),
          },
          {
            path: 'concierge/log/:id',
            canActivate: [permissionGuard('concierge.logs.view')],
            loadComponent: () =>
              import('./concierge/concierge-conversation.page').then((m) => m.ConciergeConversationPage),
          },
          {
            path: 'concierge/knowledge',
            canActivate: [permissionGuard('concierge.configure')],
            loadComponent: () => import('./concierge/concierge-knowledge.page').then((m) => m.ConciergeKnowledgePage),
          },
          {
            path: 'concierge/settings',
            canActivate: [permissionGuard('concierge.configure')],
            loadComponent: () => import('./concierge/concierge-settings.page').then((m) => m.ConciergeSettingsPage),
          },
          {
            path: 'concierge/approvals',
            canActivate: [permissionGuard('folio.post-charge')],
            loadComponent: () => import('./concierge/concierge-approvals.page').then((m) => m.ConciergeApprovalsPage),
          },
          // Guest recovery (task 4.7): cases by risk, one case, the scoring settings.
          {
            path: 'recovery',
            canActivate: [permissionGuard('recovery.cases.manage')],
            loadComponent: () => import('./recovery/recovery-cases.page').then((m) => m.RecoveryCasesPage),
          },
          {
            path: 'recovery/settings',
            canActivate: [permissionGuard('sla.policies.manage')],
            loadComponent: () => import('./recovery/recovery-settings.page').then((m) => m.RecoverySettingsPage),
          },
          {
            path: 'recovery/:id',
            canActivate: [permissionGuard('recovery.cases.manage')],
            loadComponent: () => import('./recovery/recovery-case.page').then((m) => m.RecoveryCasePage),
          },
          // Task 5.9: feature flags and the CSV import/export.
          {
            path: 'settings/features',
            canActivate: [permissionGuard('property.setup.manage')],
            loadComponent: () => import('./settings/feature-flags.page').then((m) => m.FeatureFlagsPage),
          },
          {
            path: 'settings/data',
            canActivate: [anyPermissionGuard('property.setup.manage', 'rates.manage', 'guests.export')],
            loadComponent: () => import('./settings/data-transfer.page').then((m) => m.DataTransferPage),
          },
          // Automations (task 5.3, ADR-0035): rules, the builder, templates and the run history.
          {
            path: 'automations',
            canActivate: [permissionGuard('automations.manage')],
            loadComponent: () => import('./automations/automations.page').then((m) => m.AutomationsPage),
          },
          {
            path: 'automations/new',
            canActivate: [permissionGuard('automations.manage')],
            loadComponent: () => import('./automations/automation-rule.page').then((m) => m.AutomationRulePage),
          },
          {
            path: 'automations/executions',
            canActivate: [permissionGuard('automations.manage')],
            loadComponent: () =>
              import('./automations/automation-executions.page').then((m) => m.AutomationExecutionsPage),
          },
          {
            path: 'automations/executions/:id',
            canActivate: [permissionGuard('automations.manage')],
            loadComponent: () =>
              import('./automations/automation-executions.page').then((m) => m.AutomationExecutionPage),
          },
          {
            path: 'automations/:id',
            canActivate: [permissionGuard('automations.manage')],
            loadComponent: () => import('./automations/automation-rule.page').then((m) => m.AutomationRulePage),
          },
          // Notification center and shift handover (task 3.9).
          {
            path: 'notifications',
            canActivate: [permissionGuard('notifications.view')],
            loadComponent: () => import('./notifications/notifications.page').then((m) => m.NotificationsPage),
          },
          {
            path: 'handovers',
            canActivate: [permissionGuard('handover.view')],
            loadComponent: () => import('./handovers/handovers.page').then((m) => m.HandoversPage),
          },
          {
            path: 'handovers/:id',
            canActivate: [permissionGuard('handover.view')],
            loadComponent: () => import('./handovers/handover.page').then((m) => m.HandoverPage),
          },
          // Guests (task 3.7): what a page shows follows the caller's department (matrix note 7), decided by the server.
          {
            path: 'guests',
            canActivate: [permissionGuard('guests.view')],
            loadComponent: () => import('./guests/guests.page').then((m) => m.GuestsPage),
          },
          {
            path: 'guests/reservation/:reservationId',
            canActivate: [permissionGuard('guests.view')],
            loadComponent: () => import('./guests/guest.page').then((m) => m.GuestPage),
          },
          {
            path: 'guests/:id',
            canActivate: [permissionGuard('guests.view')],
            loadComponent: () => import('./guests/guest.page').then((m) => m.GuestPage),
          },
        ],
      },
      { path: '**', redirectTo: '' },
    ],
  },
];
