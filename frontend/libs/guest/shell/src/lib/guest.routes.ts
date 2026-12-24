import { Route } from '@angular/router';
import { guestSessionGuard } from './guest.guard';
import { EndedPage, EnterPage, RoomPage, WelcomePage } from './entry/pages';
import { GuestLayout } from './layout/guest-layout';

/** The guest app's routes: entry pages, then the stay's pages (lazy, behind the session guard). */
export const guestRoutes: Route[] = [
  {
    path: '',
    component: GuestLayout,
    children: [
      { path: 'enter', component: EnterPage },
      { path: 'room', component: RoomPage },
      { path: 'welcome', component: WelcomePage },
      { path: 'ended', component: EndedPage },
      {
        path: '',
        canActivate: [guestSessionGuard],
        loadChildren: () => import('@hos/guest/feature-home').then((module) => module.guestHomeRoutes),
      },
    ],
  },
  { path: '**', redirectTo: '' },
];
