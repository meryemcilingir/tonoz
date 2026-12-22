import { inject } from '@angular/core';
import { Router, Routes } from '@angular/router';
import { AUTH_ROUTES, AuthStore, anyPermissionGuard, permissionGuard } from '@hos/shared/auth';
import { ROOMS_SET_OOO, WO_ASSIGN, WO_EXECUTE } from '@hos/staff/data-access-maintenance';

/** Property pages need a selected property; at organisation level they lead home. */
const propertyGuard = () =>
  inject(AuthStore).currentProperty() !== null || inject(Router).createUrlTree([inject(AUTH_ROUTES).home]);

/** Maintenance pages under the staff shell (task 2.4). */
export const maintenanceRoutes: Routes = [
  {
    path: 'maintenance/work-orders',
    canActivate: [propertyGuard, anyPermissionGuard(WO_EXECUTE, WO_ASSIGN)],
    loadComponent: () => import('./work-orders/work-orders.page').then((m) => m.WorkOrdersPage),
  },
  {
    path: 'maintenance/work-orders/:id',
    canActivate: [propertyGuard, permissionGuard(WO_EXECUTE)],
    loadComponent: () => import('./work-order-detail/work-order-detail.page').then((m) => m.WorkOrderDetailPage),
  },
  {
    path: 'maintenance/rooms',
    canActivate: [propertyGuard, permissionGuard(ROOMS_SET_OOO)],
    loadComponent: () => import('./room-blocks/room-blocks.page').then((m) => m.RoomBlocksPage),
  },
];
