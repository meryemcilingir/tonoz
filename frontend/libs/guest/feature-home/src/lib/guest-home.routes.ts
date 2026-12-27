import { Route } from '@angular/router';
import { HomePage } from './home.page';
import { HotelPage } from './hotel.page';
import { PrivacyPage } from './privacy.page';
import { RequestsPage } from './requests.page';
import { RoomServicePage } from './room-service.page';
import { BillPage } from './bill.page';
import { ConciergePage } from './concierge.page';

/** The stay's pages (lazy, behind the session guard of the guest shell). */
export const guestHomeRoutes: Route[] = [
  { path: '', pathMatch: 'full', component: HomePage },
  { path: 'hotel', component: HotelPage },
  { path: 'privacy', component: PrivacyPage },
  { path: 'requests', component: RequestsPage },
  { path: 'room-service', component: RoomServicePage },
  { path: 'bill', component: BillPage },
  { path: 'concierge', component: ConciergePage },
];
