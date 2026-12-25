# Frontend Architecture

## 1. Workspace

Nx monorepo under `frontend/`, Angular latest stable.

| App | Purpose | Rendering | Notes |
|---|---|---|---|
| `staff` | All staff roles (front desk, HK, maintenance, kitchen, service, management, settings) and the demo shell | SPA, PWA (installable) | Role-based shells; mobile-first for floor roles |
| `guest` | QR guest experience | SPA, PWA, very small bundle (< 200 kB initial JS gzip target) | No login; guest access token; runtime language switch; RTL |
| `landing` | Product/portfolio page, engineering deep dive | Static prerender (SSG) | No backend dependency except "Open live demo" |
| `admin` (v1.0) | Platform admin | SPA | Until then, platform functions are API-only + seed |
| `staff-e2e`, `guest-e2e` | Playwright tests | — | Also record demo GIFs/videos |

**Why one staff app with shells, not six apps:** shared auth, realtime connection, design system and navigation; role shells are lazy-loaded route trees, so a housekeeper's phone only downloads housekeeping code. **Why a separate guest app:** different security model (no staff code shipped to guests), much smaller bundle, different UX.

## 2. Libraries (Nx libs)

```
libs/
├── shared/
│   ├── ui/                 design system: Angular Material re-exports and theme (ADR-0015), shared components
│   ├── design-tokens/      CSS variables, themes (light/dark), tenant accent colour; Tailwind config (Q3)
│   ├── api-client/         generated from backend OpenAPI by ng-openapi-gen (Q5) — never hand-edited
│   ├── realtime/           SignalR connection service, stream stores, resync logic
│   ├── auth/               token storage, refresh, interceptors, guards, permission directive
│   ├── i18n/               translation loading (Transloco — Q6), locale/RTL handling, formatters
│   └── util/               pure helpers (dates in property timezone, money formatting)
├── staff/
│   ├── shell/              layout, navigation by role, property switcher, notification bell
│   ├── feature-front-desk/ feature-reservations/ feature-housekeeping/ feature-maintenance/
│   ├── feature-kitchen/    feature-service/ feature-management/ feature-settings/
│   ├── feature-demo/       demo shell, role switcher, multi-panel, isolation playground, simulator controls (2.10: start page, shell, tour)
│   └── data-access-*/      feature stores per domain
└── guest/
    ├── shell/
    └── feature-home/ feature-room-service/ feature-requests/ feature-concierge/ feature-bill/ feature-preferences/
```

**Current state (task 0.12a):** `shared/api-client` (data-access), `shared/auth` (data-access: `AuthStore`,
interceptors, guards, `*hosHasPermission`), `shared/realtime` (data-access: `RealtimeConnection`), `shared/i18n` (util:
Transloco setup, `LanguageService`), `shared/ui` (ui), `shared/util` (util: ProblemDetails helpers,
`ConnectionStatus`) and `staff/shell` (feature: routes, login, property picker, layout, empty dashboard). Task 0.12b
added `shared/design-tokens` (util: token stylesheets, `ThemeService`, tenant accent check). Tasks 2.5/2.6 added
`staff/data-access-operations` (`RoomBoardStore`, `TimelineStore`, `BusinessDayStore`, `RoomDetailsService`, pure board
and timeline helpers) and `staff/feature-operations` (Command Center, Room Board, Ops Timeline); `shared/util` gained the
display formatters (dates and times in the property's time zone, money, percent). Task 1.13 added `staff/data-access-front-desk` (`FrontDeskStore`: today's arrivals, departures, in house, conflicts, ready rooms; pure helpers) and `staff/feature-front-desk` (front desk pages and dialogs); dialogs open with the page's injector (`FrontDeskActions` is provided per page) so they see the shell's stores. Commands that create money, inventory or stays send an `Idempotency-Key` through `idempotent(key)` (an `HttpContext` read by `idempotencyKeyInterceptor` in `shared/auth`), one key per user action. Tasks 2.2/2.4/2.7 added `staff/data-access-housekeeping` (`MyTasksStore`, `HousekeepingTasksStore`), `staff/feature-housekeeping` (My tasks, Tasks & inspection), `staff/data-access-maintenance` (`WorkOrdersStore`, `RoomBlocksStore`), `staff/feature-maintenance` (Work orders, work order detail, Out of order & service) and `staff/data-access-notifications` (`NotificationsStore`, provided by the shell, whose header has the bell); page stores are provided by their page and reload on their department hint and after a reconnect. `shared/auth` gained `anyPermissionGuard` and the navigation `anyOf` for pages shared by staff and supervisors. Each lib has a `package.json` with `"sideEffects": false` so unused barrel exports are dropped from
the initial bundle. **Initial bundle budget (error at 500 kB, CI):** the SignalR client is loaded with a dynamic import when the first connection starts (`HUB_CONNECTION_FACTORY` is async), and the component library's defaults (`provideUi()`: form-field appearance, dialog services) are provided on the app's single lazy top-level route (`staffShellRoutes` → `staffAppRoutes`), never in the root config — the form-field token alone would pull Material's form field and `@angular/forms` into the start bundle. Dialog services are provided at that level too, because dialog content is created from the dialog service's injector. Libs are not buildable; their unit
tests run Angular's `@angular/build:unit-test` builder with the staff app's build options
(`buildTarget: staff:build:development`) and the lib's own `tsconfig.spec.json`, so only the lib's specs run.

**Guest app (task 3.2):** `guest/data-access` (`GuestSession`: device token in `localStorage`, guest JWT in memory,
exchange on start and after a 401, "ended" when the exchange is refused; `guestAuthInterceptor`; `GuestStayStore`: stay
and hotel, the hotel's accent colour through `ThemeService`), `guest/shell` (routes, layout with the language switch and
offline notice, entry pages) and `guest/feature-home` (home, hotel information, lazy behind the session guard). No
Angular Material, no `@angular/forms` and **no component styles** in the guest app: the CSP allows stylesheets from
`'self'` only (critical-CSS inlining is off). Initial JS about 80 kB gzip (budget: under 200 kB, measured in E2E on the
real nginx). Served by the web image's second nginx server on port 8081 (`deploy/nginx/guest.conf`), which proxies only
`/api/guest` and `/hubs/guest`.

**API client (Q5):** the backend serves its OpenAPI document (`Microsoft.AspNetCore.OpenApi`); the backend test
`ApiContractTests` compares it with the committed `libs/shared/api-client/openapi.json`, and `npm run api:generate`
turns that file into one function per operation (`src/lib/generated`, committed, CI fails on a stale copy). Code calls
`inject(Api).invoke(login, { body })`; stores own the resulting signal state.

**Session in the browser (ADR-0013):** the access token lives only in `AuthStore` (memory); the refresh token only in
the httpOnly cookie on `/api/sessions/current`. The store refreshes one minute before expiry, the interceptor refreshes
once on a 401 and retries the request (concurrent 401s share one refresh, because reuse of a refresh token revokes the
session), and at startup a refresh restores the session after a reload. Everything is same-origin: the dev server
proxies `/api` and `/hubs`, the staff container's nginx does the same.

Nx module boundary rules (`@nx/enforce-module-boundaries` with tags): `scope:guest` cannot import `scope:staff`; `type:feature` → `type:data-access|ui|util`; `type:ui` imports only `type:ui|util`.

## 3. Patterns

- Standalone components only; `OnPush` everywhere; **zoneless** change detection.
- Signals for state; feature stores (NgRx SignalStore — Q4) per domain, e.g. `RoomBoardStore`, `MyTasksStore`.
- New control flow (`@if`, `@for`, `@defer` for heavy panels).
- HTTP via generated client; interceptors add `Authorization`, `X-Correlation-Id`, `Idempotency-Key` (for marked commands), and handle 401 refresh.
- Commands are **optimistic only when safe** (task status changes); money/inventory commands wait for the server.
- Forms: typed reactive forms; server validation errors mapped to fields (ProblemDetails `errors`).
- Errors: global ProblemDetails handler → toast + inline; concurrency 409 → "This item changed. Reload?" dialog.

## 4. Realtime on the client

- One SignalR connection per app session (`shared/realtime`).
- Each store subscribes to message types it cares about and applies them to its signal state.
- On reconnect: each active store calls its `resync()` (REST refetch) — see `docs/01-architecture/realtime.md`.
- Connection status indicator in the shell.

## 5. Permissions in the UI

- Token-derived permission set loaded at login (`GET /api/me/permissions?propertyId=`).
- `*hasPermission="'folio.view'"` structural directive and route guards hide what users can't use.
- The UI is a convenience; the API is the enforcement (never rely on hidden buttons).

## 6. Design system

- Component library: **Angular Material + CDK** (ADR-0015), imported only through `@hos/shared/ui` (lint rule).
- **Theming only through the Material 3 token system:** the Sass theme API (`mat.theme`, `mat.theme-overrides`,
  per-component `*-overrides` mixins) and the `--mat-sys-*` CSS variables. Our design tokens (0.12b) are CSS variables
  that feed those. **No `::ng-deep`, no `ViewEncapsulation.None` to restyle Material, no selectors on Material's
  internal classes or DOM (`.mat-mdc-*`, `.mdc-*`).** If tokens cannot express a need, build our own component in
  `libs/shared/ui` (with CDK). Tailwind handles layout around components, never their inside.
- **Design tokens (task 0.12b):** the source of truth is `docs/design/design-tokens.md` (the written tokens win over the
  mockups in `docs/design/*.png`, which give the general direction only — owner, 2026-12-14). `libs/shared/design-tokens`
  holds them as CSS variables: colour (neutral surfaces and text, tenant accent, room states per dimension —
  occupancy, cleanliness, operational, privacy — feedback, connection), spacing, radius, typography, elevation, motion,
  z-index; light in `:root`, dark in `[data-theme="dark"]`. The Tailwind theme maps them to `hos-*` utilities
  (`bg-hos-surface`, `text-hos-sm`, `rounded-hos-md`, `border-hos-clean-dirty-indicator`…) and **removes Tailwind's
  default palette, type scale, radii and shadows**, so a component cannot hard-code a colour. The Material theme
  (`libs/shared/ui/src/styles/theme.scss`) points the `--mat-sys-*` variables and a few component tokens (button
  shape/height, sidenav width) at the same tokens.
- **Light/dark and tenant accent at runtime:** `ThemeService` (`provideTheme()`) sets `data-theme` on `<html>` — the
  user's stored choice, else the system preference — and `setTenantAccent({ light, dark })` sets the accent only when
  it has WCAG AA contrast (4.5:1 for text on it, 3:1 against the background); otherwise that theme keeps the neutral
  default. Semantic status colours never derive from the accent. The accent's source (a tenant setting in the
  session response) follows in 2.9; Harbor City Hotel gets its own accent in the isolation playground (2.11).
- **Fonts and icons are self-hosted** (Q16): Cormorant Garamond (brand only), IBM Plex Sans (UI), IBM Plex Mono
  (room numbers, dates, amounts, KPIs), Material Symbols Outlined (variable, FILL + wght axes; subset at build time to the icons the code uses, ADR-0017). No font CDN. Icons are
  rendered by `<hos-icon name="…">`, whose `name` is typed `IconName` (canonical names of the font, so typos and
  names built at runtime are compile errors) (decorative, `aria-hidden`, ligature through generated content so it never leaks
  into text or accessible names); every icon sits next to a text label.
- **Root font size** stays at the browser default and the body uses `--text-base` (14px); the reason is recorded in
  design-tokens.md §5.
- **Live operations (tasks 2.5, 2.6):** the shell layout provides one `RoomBoardStore`, `TimelineStore` and
  `BusinessDayStore` per session; each loads only with its permission and a selected property, applies its realtime
  message (`RealtimeConnection.onMessage(type, …)`, newer sequence wins) and reloads / catches up after every reconnect.
  A live change plays `hosLiveHighlight` on the changed element (WAAPI glow, skipped with reduced motion).
- **Shell layout:** header (brand, property switch, business date, property time zone and local time, live status,
  theme, account menu with language and sign-out) and a
  216px sidebar; below 1024px the sidebar becomes an overlay drawer opened from the header and the property switch
  moves into it. The sidebar lists only pages that exist (owner, 2026-12-14), filtered by permission
  (`libs/staff/shell/src/lib/layout/navigation.ts`); each new page adds one entry.
- Room status colours are consistent everywhere (board, lists, badges) and never the only signal (icons + text for accessibility).
- Dark mode from day one (kitchen and night shift use).
- Touch targets ≥ 44 px on floor-staff screens; one-hand reachable primary actions on mobile.
- Empty, loading (skeletons), error and offline states designed for every list. Errors use `hos-load-error`
  (`libs/shared/ui`): a sentence in the user's words, `role="alert"`, and a retry — never an endless skeleton or an
  empty list. A detail page shows "not found" only for a 404 (`isNotFound`, `shared/util`); any other failure is a
  load error. Pages that need the business date show the load error while `BusinessDayStore.failed()` (retried every
  15 s). The shell announces a lost connection in a banner under the header (live connection down for 5 s, or the
  browser offline); a short reconnect only shows in the header indicator (task 2.12).
- Motion: subtle highlight animation when a live update arrives (the "it's alive" moment in the demo).

## 7. i18n

> **Translation quality (owner, 2026-12-24, Q22):** the guest app's **German, Russian and Arabic texts were drafted by an AI assistant and have not been reviewed by native speakers.** English is the source; Turkish is reviewed by the owner.

- Staff: EN (default), TR. Guest: EN, TR, DE, RU, AR (RTL).
- **Guest app (task 3.2):** translations in `apps/guest/public/i18n/<lang>.json` (a unit test keeps the five files complete and parameter-equal); `<html lang dir>` follows the language; layout uses logical properties so RTL needs no second stylesheet; **IBM Plex Sans Arabic** (Q19) is a separate stylesheet (`/fonts/arabic.css`, woff2 copied from `@fontsource/ibm-plex-sans-arabic`) added on the first switch to Arabic — no other language downloads it (E2E). Cyrillic subsets of Plex Sans and Cormorant are included for Russian (unicode-range: fetched only when used).
- **Turkish suffixes never attach to an interpolated value (owner, 2026-12-25).** Vowel harmony and consonant
  assimilation depend on the value (`Aurora'ya` but `Harbor'a`, `10:00'da` but `11:30'da`), so a TR string never writes
  `{{ hotel }}'e` or `{{ time }}'da`. Rephrase so the value stands alone, usually after a colon or a separator:
  `Son çıkış saati: {{ time }}`, `Hoş geldiniz · {{ hotel }}`. Numbers followed by a noun (`{{ minutes }} dakika`) are
  fine. The rule holds for every app and every future TR string; reviewers reject a suffix glued to `}}`.
- Runtime language switch (Transloco — Q6); lazy-loaded translation files per feature.
- Dates/times always shown in **property timezone**, money in property currency, formatted with the user's locale.
- Content from the tenant (menu items, FAQ) is stored multilingual (`i18n` jsonb) with fallback to the default language.

## 8. PWA and offline

- v0.x: installable PWAs, cached shell/assets, clear offline banner; commands disabled offline.
- **Guest app (task 3.2, ADR-0023):** `@angular/service-worker` with asset groups only (`apps/guest/ngsw-config.json`; no `dataGroups`, `/api` and `/hubs` excluded from navigation), web manifest with 192/512 px and maskable icons (`tools/guest/make-guest-icons.mjs`), registered when stable; an offline notice under the header. E2E checks the generated `ngsw.json`.
- v1.0: offline queue for housekeeping/maintenance status updates (idempotency keys make replay safe).

## 9. Quality

- Unit tests for stores and pure logic; component tests for complex components (room board cell, KDS ticket).
- Playwright E2E for key flows (see `apps-pages-and-flows.md` §4) and for demo recording.
- Lighthouse budget for the guest app (performance ≥ 90, accessibility ≥ 95) and the landing page (performance, accessibility and SEO ≥ 95; `@lhci/cli` in the E2E workflow, `frontend/lighthouserc.json`).
