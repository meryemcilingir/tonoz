import { RenderMode, ServerRoute } from '@angular/ssr';

/** Everything is prerendered at build time (Q14: static, no server at run time). */
export const serverRoutes: ServerRoute[] = [{ path: '**', renderMode: RenderMode.Prerender }];
