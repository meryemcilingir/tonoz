import { inject } from '@angular/core';
import { Router, Routes } from '@angular/router';
import { AUTH_ROUTES, AuthStore, permissionGuard } from '@hos/shared/auth';
import { HK_ASSIGN, HK_EXECUTE } from '@hos/staff/data-access-housekeeping';

/** Property pages need a selected property; at organisation level they lead home. */
const propertyGuard = () =>
  inject(AuthStore).currentProperty() !== null || inject(Router).createUrlTree([inject(AUTH_ROUTES).home]);

/** Housekeeping pages under the staff shell (task 2.2). */
export const housekeepingRoutes: Routes = [
  {
    path: 'housekeeping/my-tasks',
    canActivate: [propertyGuard, permissionGuard(HK_EXECUTE)],
    loadComponent: () => import('./my-tasks/my-tasks.page').then((m) => m.MyTasksPage),
  },
  {
    path: 'housekeeping/tasks',
    canActivate: [propertyGuard, permissionGuard(HK_ASSIGN)],
    loadComponent: () => import('./tasks/housekeeping-tasks.page').then((m) => m.HousekeepingTasksPage),
  },
];
