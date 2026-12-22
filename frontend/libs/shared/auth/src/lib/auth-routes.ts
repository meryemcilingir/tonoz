import { InjectionToken } from '@angular/core';

/**
 * Where the guards send a user. Apps override it when their routes differ. The staff home is `/command-center`: the
 * site root belongs to the public landing page (task 2.13), which nginx serves for exactly `/`.
 */
export interface AuthRoutes {
  readonly login: string;
  readonly selectProperty: string;
  readonly home: string;
}

export const AUTH_ROUTES = new InjectionToken<AuthRoutes>('AUTH_ROUTES', {
  providedIn: 'root',
  factory: () => ({ login: '/login', selectProperty: '/select-property', home: '/command-center' }),
});
