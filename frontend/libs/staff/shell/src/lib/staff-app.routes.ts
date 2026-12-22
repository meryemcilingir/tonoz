import { Routes } from '@angular/router';
import { anonymousGuard, authGuard, contextSelectedGuard } from '@hos/shared/auth';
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
        ],
      },
      { path: '**', redirectTo: '' },
    ],
  },
];
