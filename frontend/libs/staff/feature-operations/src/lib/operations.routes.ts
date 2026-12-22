import { Routes } from '@angular/router';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { AUTH_ROUTES, AuthStore, permissionGuard } from '@hos/shared/auth';
import { BOARD_PERMISSION, TIMELINE_PERMISSION } from '@hos/staff/data-access-operations';

/**
 * Operations pages under the staff shell. The shell layout provides `RoomBoardStore`, `TimelineStore` and
 * `BusinessDayStore`, so the pages share one live copy. Each page needs its permission (the API checks it again);
 * Command Center is the home page (`/command-center`; the site root is the landing page) and shows only the parts the
 * user may see.
 */
/** Property pages need a selected property; at organisation level they lead home (which explains what to do). */
const propertyGuard = () =>
  inject(AuthStore).currentProperty() !== null || inject(Router).createUrlTree([inject(AUTH_ROUTES).home]);

export const operationsRoutes: Routes = [
  {
    path: 'command-center',
    loadComponent: () => import('./command-center/command-center.page').then((m) => m.CommandCenterPage),
  },
  {
    path: 'room-board',
    canActivate: [propertyGuard, permissionGuard(BOARD_PERMISSION)],
    loadComponent: () => import('./room-board/room-board.page').then((m) => m.RoomBoardPage),
  },
  {
    path: 'ops-timeline',
    canActivate: [propertyGuard, permissionGuard(TIMELINE_PERMISSION)],
    loadComponent: () => import('./ops-timeline/ops-timeline.page').then((m) => m.OpsTimelinePage),
  },
];
