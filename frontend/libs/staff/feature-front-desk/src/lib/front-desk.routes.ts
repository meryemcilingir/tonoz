import { inject } from '@angular/core';
import { Router, Routes } from '@angular/router';
import { AUTH_ROUTES, AuthStore, permissionGuard } from '@hos/shared/auth';
import { FrontDeskPermissions } from './shared/permissions';

/** Front desk pages need a selected property; at organisation level they lead home (which explains what to do). */
const propertyGuard = () =>
  inject(AuthStore).currentProperty() !== null || inject(Router).createUrlTree([inject(AUTH_ROUTES).home]);

/**
 * Front desk pages under the staff shell (task 1.13). The shell layout provides `FrontDeskStore` next to the board,
 * so the dashboard, the Command Center and the dialogs share one copy of the day's lists.
 */
export const frontDeskRoutes: Routes = [
  {
    path: 'front-desk',
    canActivate: [propertyGuard, permissionGuard(FrontDeskPermissions.view)],
    loadComponent: () => import('./dashboard/front-desk.page').then((m) => m.FrontDeskPage),
  },
  {
    path: 'availability',
    canActivate: [propertyGuard, permissionGuard(FrontDeskPermissions.view)],
    loadComponent: () => import('./availability/availability.page').then((m) => m.AvailabilityPage),
  },
  {
    path: 'reservations',
    canActivate: [propertyGuard, permissionGuard(FrontDeskPermissions.view)],
    loadComponent: () => import('./reservations/reservations.page').then((m) => m.ReservationsPage),
  },
  {
    path: 'reservations/new',
    canActivate: [propertyGuard, permissionGuard(FrontDeskPermissions.create)],
    loadComponent: () => import('./reservations/new-reservation.page').then((m) => m.NewReservationPage),
  },
  {
    path: 'reservations/:id',
    canActivate: [propertyGuard, permissionGuard(FrontDeskPermissions.view)],
    loadComponent: () => import('./reservations/reservation-detail.page').then((m) => m.ReservationDetailPage),
  },
  {
    path: 'stays/:id',
    canActivate: [propertyGuard, permissionGuard(FrontDeskPermissions.view)],
    loadComponent: () => import('./stay/stay.page').then((m) => m.StayPage),
  },
  // Late charges (task 3.5, B7): amounts that reached a stay after check-out, settled or written off here.
  {
    path: 'late-charges',
    canActivate: [propertyGuard, permissionGuard(FrontDeskPermissions.folio)],
    loadComponent: () => import('./late-charges/late-charges.page').then((m) => m.LateChargesPage),
  },
  {
    path: 'night-audit',
    canActivate: [propertyGuard, permissionGuard(FrontDeskPermissions.nightAudit)],
    loadComponent: () => import('./night-audit/night-audit.page').then((m) => m.NightAuditPage),
  },
];
