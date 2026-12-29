# Roadmap: Phases, Tasks and Acceptance Criteria

Capacity assumption: 15–20 h/week; about 2–3 h/week of that is reserved for showcase work (README, screenshots, articles, LinkedIn). Estimates are in weeks of that capacity.

Status legend: ☐ todo · ◐ in progress · ☑ done. Update this file as work progresses.

| Phase | Name | Weeks | Ends with |
|---|---|---|---|
| 0 | Foundations | 1–4 | Walking skeleton with isolation, auth, outbox |
| 1 | Core PMS | 5–10 | Reservations → stay → folio → night audit |
| 2 | Live Operations & Demo | 11–16 | **v0.1 release** |
| 3 | Guest Experience | 17–25 | **v0.2 release** |
| 4 | Secure AI & Recovery | 26–31 | **v0.3 release** |
| 5 | Automation | 32–38 | **v0.4 release** |
| C1 | Insights & Revenue *(commercial track, tentative)* | +9 | **v0.5 release** |
| C2–C3 | Payments & Accounting *(commercial track, tentative)* | +16 | **v0.6 release** |
| 6 + C4 | SaaS Readiness + Turkey compliance | 39–50, +8 | **v1.0 release** |

**Commercial track (accepted as a plan by the owner, 2026-12-27 — tentative until a pilot hotel and a company exist):** rates & revenue, payments, accounting and
the Turkey compliance package (section "Commercial track" below). v0.4 keeps automation and 5.8–5.9; 5.6 (KPIs) and 5.7
(price suggestions) move to v0.5 with the rates work; 6.5 is replaced by the Turkey package (C4). The week estimates
are not binding.

---

## Phase 0 — Foundations (weeks 1–4)

Open questions Q2–Q4 and Q6–Q8 were resolved on 2026-12-12 (see `open-questions.md`). Q5 (API client generator) was decided by a spike in task 0.12a (ng-openapi-gen). Task 0.12 was split into 0.12a (frontend infrastructure without design) and 0.12b (design) by the owner on 2026-12-12; Q2 was revised to Angular Material + CDK (ADR-0015) because PrimeNG 22 left the MIT licence. Task 0.4 was split into 0.4a and 0.4b by the owner on 2026-12-12; the transaction and idempotency pipeline behaviours moved from 0.4b to 0.6 and 0.9 (owner, 2026-12-12), because they are meaningless without a database.

| # | Task | Acceptance criteria |
|---|---|---|
| 0.1 | ☑ Repository, solution and Nx workspace | Structure matches `repository-structure.md`; `dotnet build` and `nx run-many -t build` succeed; `.editorconfig`, analyzers, nullable, warnings-as-errors |
| 0.2 | ☑ Docker Compose | `docker compose up` starts PostgreSQL, API, observability UI; API health `/health/ready` is green. Secrets only from `.env` (`.env.example` committed). Staff app container moved to 0.12 (owner, 2026-12-12) |
| 0.3 | ☑ CI pipeline | GitHub Actions runs backend build+tests, frontend lint+test+build on every push; status badge in README |
| 0.4a | ☑ BuildingBlocks primitives | `Result`/`Error` (typed errors with `<area>.<snake_case>` codes); `Money` (B4 scale/range, currency mismatch throws); `IClock` + `SystemClock`; first backend test project with unit tests, run in CI |
| 0.4b | ☑ BuildingBlocks pipeline | Dispatcher with pipeline (logging, validation); `Result` → ProblemDetails mapping (`code`, `errors`, `traceId`); Serilog. Transaction behaviour moved to 0.6, idempotency behaviour to 0.9 (owner, 2026-12-12) |
| 0.5 | ☑ Module skeleton + architecture tests | Platform, Identity, PropertySetup modules registered; NetArchTest suite fails when a module references another module's internals (verified by a deliberate failing sample in a test) |
| 0.6 | ☑ Tenant context + RLS | Tenant resolved from claims; dispatcher transaction behaviour for commands (moved from 0.4b) and read-only transaction for queries, both running the interceptor below; `SET LOCAL app.tenant_id` interceptor; migration helper enabling/forcing RLS; tests: query without context returns 0 rows (T1, T2); migration test asserts every `tenant_id` table has forced RLS |
| 0.7 | ☑ Identity | Login, refresh rotation with reuse detection, logout; system role templates; scoped role assignments; permission policy; startup check that every endpoint has a permission |
| 0.8 | ☑ Outbox/inbox | Outbox write in same transaction; processor with backoff, `Failed` state, replay endpoint (`platform.outbox.manage`); inbox dedup; tests for crash-before-publish, duplicate delivery, poison message, parallel processors (E1–E3) |
| 0.9 | ☑ Idempotency + audit | `Idempotency-Key` behaviour per E5 with tests (dispatcher idempotency behaviour, moved from 0.4b); audit interceptor writes before/after for `[Audited]` entities |
| 0.10 | ☑ Tenant isolation suite | Generic test enumerating all endpoints with cross-tenant ids; runs in CI; reports endpoint count |
| 0.11 | ☑ Realtime skeleton | `OperationsHub` with server-side groups; test proving tenant B never receives tenant A messages (T3) |
| 0.11b | ☑ Scheduled maintenance | `BackgroundService` + `PeriodicTimer` (Q9): audit partitions for the current + ≥ 3 next months, deletion of expired idempotency records and of outbox rows processed > 7 days ago; role decided in ADR-0014; month boundary tested with a fake clock (owner, 2026-12-12) |
| 0.12a | ☑ Frontend foundation (infrastructure) | Q5 spike and decision; Nx libs `shared/api-client`, `auth`, `realtime`, `i18n`, `ui`, `util` and `staff/shell`; login with the access token in memory, refresh via cookie (ahead of expiry, on 401 with one retry, at startup), logout, property selection end to end with the backend; permission directive and route guards; Transloco EN/TR; SignalR service with reconnect and status indicator; Angular Material (ADR-0015) and Tailwind set up, theme neutral; staff app container in Docker Compose (moved from 0.2); Playwright "login → property selection → empty dashboard → logout" |
| 0.12b | ☑ Frontend foundation (design) | Design tokens as CSS variables (semantic colours incl. room status, spacing, radius, typography, elevation, motion), light/dark, tenant accent; Material themed only through the Material 3 token system (Sass theme API, `--mat-sys-*`), no `::ng-deep` or overrides of Material internals (ADR-0015); visual design of the shell, login and property picker |
| 0.13 | ☑ Showcase | README as a showcase: summary, highlights (built vs. planned, clearly marked), Mermaid architecture diagram, stack, how to run, tests and CI/E2E badges incl. the tenant isolation numbers, ADR links, roadmap, licence note; ADRs 0001–0015 committed |

**Note for 0.12b (2026-12-14):** design source `docs/design/` (owner): `design-tokens.md` is binding, the mockups give the general direction only (the light Command Center, 05, for layout; the dark one, 06, for colours; the navy menu, photography and coloured KPI boxes of `00-design-system.png` are not used). New lib `shared/design-tokens` (tokens, Tailwind theme without the default palette, `ThemeService` with the contrast-checked tenant accent); `hos-icon`, `hos-theme-toggle`; shell with header, permission-filtered sidebar (only existing pages, owner) and account menu; login and picker redesigned. Approved new packages (Q16): `@fontsource/cormorant-garamond`, `@fontsource/ibm-plex-sans`, `@fontsource/ibm-plex-mono`, `@fontsource-variable/material-symbols-outlined`, all self-hosted (no Google Fonts CDN). The accent's source (tenant setting) moved to 2.9. Deviation from the token file: root font size stays 16px (Material's rem sizes), body text 14px.

**Note for 0.13 (2026-12-13):** the test-count and tenant-isolation badges are static shields.io badges taken from the CI run summary and updated by hand per task; task 2.11 replaces them with a badge generated by CI (as planned).

**Note for 0.12a (2026-12-12):** backend additions for the frontend: OpenAPI document (`Microsoft.AspNetCore.OpenApi`, served in Development, snapshot `frontend/libs/shared/api-client/openapi.json` checked by `HospitalityOS.Api.Tests`), `GET /api/me/permissions`, tenant and property names in every session response (`ITenantDirectory`, definer function `platform.directory_names`, ADR-0013 §9). Dev seed `scripts/seed/dev-seed.sql` (replaced by the template hotel of 1.1); E2E workflow `e2e.yml` runs the compose stack. Nx libraries are not buildable: their unit tests run Angular's unit-test builder with the staff app's build options. Approved new packages: Microsoft.AspNetCore.OpenApi, @angular/material + @angular/cdk, @microsoft/signalr, Tailwind v4 (`@tailwindcss/postcss`, `postcss`), nginx (unprivileged) image.

**Follow-up to 0.6 (owner, 2026-12-12):** a missing tenant context is refused at the HTTP edge — 401 without credentials, 403 `tenant.context_missing` when authenticated without a valid `tid`/`pid`; tenant-less database access inside the code stays a 500.

**Note for 0.11b and the Phase 0 decisions (owner, 2026-12-12):** approved — JwtBearer and the test-only SignalR client packages; the own-rows policy for reads only; idempotency inside the transaction; the `idempotency` schema; outbox `sequence` per table (the Ops Timeline will number its own entries for client catch-up). Scheduled maintenance runs as `hos_platform` (ADR-0014). Deferred to the phases that need them: permission cache (with the tenant-prefixed cache, T5), outbox Dismiss (audited) with the platform admin app (6.2), realtime department groups with Housekeeping/Maintenance (2.1–2.4) and stay groups with the guest hub (3.1–3.3).

**Note for 0.11 (2026-12-12):** `OperationsHub` with user, property (`timeline.view`) and board (`hk.board.view`) groups; department/stay groups and the `UserAccessChanged` disconnect come with the modules that need them. Test-only dependency `Microsoft.AspNetCore.SignalR.Client` (the "two HubConnections" test of realtime.md §8). The isolation suite now also calls the hub endpoints (methods unspecified → GET and POST).

**Note for 0.8 (2026-12-12):** `hos_platform` (BYPASSRLS) added to the init script per ADR-0012 — existing local volumes need `docker compose down -v` once; new secret `HOS_PLATFORM_PASSWORD`. The processor claims with `hos_platform` and handles every message as `hos_app` in the message's tenant. Per-table `sequence` instead of one per database. Open: dismiss (audited), cleanup of processed rows after 7 days (with Q9), first real event (Phase 1).

**Note for 0.10 (2026-12-12):** the suite covers all 6 current endpoints (health and sign-in; no tenant-data endpoint exists yet). From phase 1 on, each new tenant resource with its own route parameter needs one line in `IsolationSeed.ForeignId` (and a seeded row of tenant B), otherwise the suite fails. The CI summary shows the report; the README badge with the endpoint count follows in 2.11.

**Note for 0.9 (2026-12-12):** the idempotency behaviour runs *inside* the transaction (pipeline: logging → validation → transaction → idempotency → handler) so the stored result commits with the change; an advisory lock answers concurrent duplicates with 409. New infrastructure schemas `idempotency` and `audit` (monthly partitions + default, append-only). Open: scheduled partition creation and expired-record cleanup (with Q9), explicit audit calls for login/impersonation/export.

**Note for 0.7 — tenant-less sign-in (owner-approved design, 2026-12-12, ADR-0013, rule T7):** only `Login`, `RefreshSession`, `Logout` and `SelectProperty` implement `ITenantlessRequest` (architecture test); `identity.users`/`sessions`/`refresh_tokens` are global without RLS; `memberships` and `role_assignments` add a read-only `own_rows_read` policy on `app.user_id`, set by `DbSession.ActAsUserAsync` only after the user is verified. The test-only authentication handler of 0.6 is replaced by real JWT bearer validation. Open follow-ups: permission cache, login rate limiting, login audit entries (0.9).

**Note for 0.6 — database roles (resolved, owner, 2026-12-12, ADR-0012):** the API connects as `hos_app` (`NOSUPERUSER NOBYPASSRLS`, owns nothing, DML only via default privileges); `hos_migrator` owns the schemas/tables and runs migrations (at startup in development); the bootstrap superuser only creates roles and the database through `deploy/postgres/init/01-roles.sh`, which the integration tests reuse. `hos_platform` (`BYPASSRLS`) follows in 0.8. Existing local databases need `docker compose down -v` once.

**Phase exit**: a logged-in user of tenant A sees an empty dashboard; all suites green; `docker compose up` works on a clean machine.

## Phase 1 — Core PMS (weeks 5–10)

| # | Task | Acceptance criteria |
|---|---|---|
| 1.1 | ☑ PropertySetup | CRUD for settings, floors, room types, rooms; seed template hotel "Aurora" (42 rooms); `property.room-changed` events |
| 1.2 | ☑ Rates | Rate plans (BAR + derived percent-off), daily rate grid editing per room type × date range |
| 1.3 | ☑ Inventory | Inventory rows generated for a 730-day horizon on property creation and extended daily; physical count follows room changes |
| 1.4 | ☑ Availability search | Returns room types with availability and total price per rate plan for a date range; p95 < 300 ms on seed data (R1, R2) |
| 1.5 | ☑ Create reservation | Idempotent command; price snapshot (R3); test: 20 parallel requests for the last room → exactly 1 success (R1) |
| 1.6 | ☑ Modify / cancel | Atomic release-and-reconsume (R5); cancellation releases inventory and computes penalty (R4); tests for failure leaving original intact |
| 1.7 | ☑ Room assignment | Manual assign + auto-suggest; `EXCLUDE` constraint; test: overlapping insert via raw SQL fails with 23P01 (R6); type match/upgrade recorded (R7) |
| 1.8 | ☑ Check-in | F1, F2, M4; events consumed by Billing (folio) and Insights; warning + audited override for dirty room. **Business date:** until now Reservations uses the property's *local calendar date* as "today" (it may not call FrontDesk); when FrontDesk introduces `BusinessDay`, Reservations switches to the business date (e.g. via the `frontdesk.business-date-advanced` event or a date passed by the FrontDesk commands) (owner, 2026-12-13) |
| 1.9 | ☑ Walk-in, extension, room move | F3, F4 (proposes move when unavailable), F5 transactional exception with rollback test |
| 1.10 | ☑ Billing core | Folio, charges, payments, reversals (B1–B6); DB grants make `folio_entries` insert-only (test) |
| 1.11 | ☑ Check-out | F6 transactional exception: balance ≠ 0 rejected; failure in either module rolls back both (test) |
| 1.12 | ☑ Minimal night audit | F8–F10; steps persisted; double start rejected; re-run posts each room charge once (B3). **Business date:** the date roll is the moment Reservations must follow the business date instead of the property's calendar date (availability, arrival checks, inventory horizon) — verify it here (owner, 2026-12-13) |
| 1.13 | ☑ Front desk UI | Dashboard, availability calendar, reservation wizard, assignment, check-in/out, walk-in, extend, move dialogs, stay + folio, night audit wizard; flows F-1, F-4, F-5 pass in Playwright |
| 1.14 | Showcase | Article: "Never double-sell a room: optimistic concurrency + PostgreSQL exclusion constraints" |

**Note for 1.1 (2026-12-13):** settings, floors, room types and rooms for the property selected in the session (403 `tenant.property_context_missing` without one); reads also need `property.setup.manage`. The currency is fixed after the first configuration (B4). Room types are deletable only if no room ever used them; rooms are deactivated, never deleted. Template hotel in `scripts/seed/dev-seed.sql` (owner decisions 2026-12-13): "Aurora Istanbul" became **Aurora Boutique Hotel** (Europe/Istanbul, EUR, 3 floors, 42 rooms; since the design brief STD ×16, SUP ×10, DLX ×10, FAM ×4, STE ×2 — 204 Deluxe at EUR 142, 207 Superior), "Aurora Bodrum" stays with settings only; a test loads the seed against the migrated schema.

**Note for 1.2 (2026-12-13):** Reservations module created (schema `reservations`). One base plan (BAR) per property, derived plans by percent off only (release-scope.md); derived prices are computed, not stored. Rate grid edits are one set-based upsert (≤ 731 days). Reservations uses the property's local calendar date as "today": it cannot read FrontDesk's business date (sync graph FrontDesk → Reservations). JSON enums are serialised as names (`JsonStringEnumConverter`); OpenAPI descriptions have normalised line endings. Dev seed: 3 policies, BAR + ADV (−10 %) + NRF (−15 %), BAR prices for 730 days.

**Note for 1.3 (2026-12-13):** inventory rows are created and recounted by Reservations' consumers of `property.room-type-changed`, `property.room-changed` and `property.settings-changed` (no `platform.property-created` publisher exists yet; a property gets inventory as soon as it has settings and room types). Recounts never touch past nights; a reduction below what is sold applies and raises `reservations.inventory-conflict-detected` (M1 analogy). Daily extension (owner decision): scheduled property command — `hos_platform` reads only `tenant_id, property_id` (column-level grant, tested), the command runs as `hos_app` per tenant (ADR-0014 note). `GET /api/room-type-inventory` added for the availability calendar.

**Note for 1.4 (2026-12-13):** `GET /api/availability` (`reservations.view`); sold-out types are listed with `available = 0` for alternatives (F-4); pricing shared with booking (`StayPricing`). Measured on the dev seed (100 random searches, in-process HTTP): p50 22 ms, p95 31 ms.

**Note for 1.5 (2026-12-13):** `POST /api/reservations` (Idempotency-Key, `reservations.create`) and `GET /api/reservations/{id}` (`reservations.view`). Guest data is a **booker snapshot on the reservation** (owner decision: no Guests module in phase 1; `bookerGuestId` stays null until it exists) — personal data, so it is not audited, not logged and not in the event; erasure must cover it (note added to 6.3). R1: optimistic concurrency on `xmin` with a savepoint per attempt and up to 3 retries; "20 parallel requests for the last room → exactly 1 success" passes repeatedly. `WalkIn` source is reserved for the walk-in command (1.9). Overbooking beyond the limit (R8) and the ~120 demo reservations of the template (data-and-persistence §7) are not part of 1.5.

**Note for 1.6 (2026-12-13):** `PUT /api/reservations/{id}` (`reservations.modify`, row version → 409 `reservations.stale_version`) replaces dates and the complete set of lines as one net inventory change (R5: a failure rolls the whole transaction back); pricing rule **R10** (owner decision) added to business-rules.md. `POST /api/reservations/{id}/cancellation` (`reservations.cancel`) releases every night and records the penalty from the snapshot policy (R4) as due — there is no folio before arrival. Deadline = arrival day at the property's check-in time minus the free hours. Room assignments follow in 1.7.

**Note for 1.7 (2026-12-13):** `PUT/DELETE /api/reservations/{id}/lines/{lineId}/room`, `GET …/room-suggestions` (`reservations.assign-room`). R6's final guard is `EXCLUDE USING gist (tenant_id =, room_id =, daterange(from_date, to_date, '[)') &&) WHERE status = 'Active'` (btree_gist in the `reservations` schema); without it the parallel test let two assignments through. Suggestions: free active rooms of the booked type only (upgrades are a deliberate choice, R7). A modification keeps the room when it still fits and is free, otherwise the line needs a new room; cancellation releases it. OOS blocking (M3) follows with Maintenance (2.3).

**Note for 1.8 (2026-12-13):** FrontDesk module created (schema `frontdesk`, business day, stays, occupancy). **ADR-0016 supersedes ADR-0004** (owner): check-in, walk-in, extension, room move and check-out are atomic across FrontDesk and Reservations (Billing at check-out); each gets a rollback test from both sides (fault injection). The business date starts at the property's local date and is passed to Reservations as a parameter. M4/F1 run through the room readiness port: no data until 2.1/2.3 (owner), logic tested with a fake. The folio is opened by Billing from `stay-checked-in` in 1.10; Insights consumes in 2.5.

**Note for 1.9 (2026-12-13):** walk-in, extension and room move are ADR-0016 operations, each with rollback tests from both modules. The F5 acceptance ("transactional exception with rollback test") is covered for all three. v0.1 limitation: extensions of reservations with several rooms are refused (`reservations.extension_multi_line`). A taken room answers the extension with proposals and changes nothing.

**Note for 1.10 (2026-12-13):** Billing module (schema `billing`); folio opened from `frontdesk.stay-checked-in`; B1–B6 tested; `folio_entries` insert-only by grants. B6 uses the new permission `folio.reverse-above-limit` (FDM, GM; owner). The architecture test's synchronous graph now ignores integration event types (owner): event consumption is asynchronous by definition (modules.md §2), and two new rule-verification samples prove both directions.

**Note for 1.11 (2026-12-13):** check-out is atomic with Billing (ADR-0016), rollback tested from both sides; the reservation's `CheckedOut` status and the release of an early departure's nights (F7) follow from `frontdesk.stay-checked-out` (Reservations consumer, business date from the event). Fixed on the way (task 1.10 PR): two concurrent conflicting room assignments can deadlock on the exclusion index (40P01) — now a 409 like 23P01.

**Note for 1.12 (2026-12-13):** night audit as an orchestrator with five persisted steps, each its own transaction; resume and B3 proven by a test that fails step 4, forces a second emission of the room charges and resumes. Business date (owner): FrontDesk passes it to every operation it starts; Reservations and Billing keep local copies from `business-date-advanced` for their own reads; a date ahead of the calendar cannot be audited. Daily figures are captured for the KPIs of 5.6.

**Note for 1.13 (2026-12-14):** `libs/staff/feature-front-desk` + `data-access-front-desk`: Front Desk dashboard (today's arrivals — also those without a room —, departures, in house, conflicts for 14 days, rooms ready), availability calendar (14 nights × room type with rooms left and BAR, additive `baseRate` on `GET /api/room-type-inventory`), reservations list, new reservation wizard (dates → type and rate → guest with ETA → confirm; one Idempotency-Key per confirmation via the new `idempotencyKeyInterceptor`; "No availability — just sold" with alternatives, F-4), reservation detail (assignment from suggestions ranked by what the guest can enter now, release, check-in, cancellation), stay + folio (payment, charge, reversal, extension, room move, check-out) and the night audit wizard (steps, resume, "not over yet" as the no-op). Dialogs: check-in (dirty room → audited override reason; OOO/OOS cannot be overridden), check-out (pay the balance, then close), walk-in, extend (proposals when the room is taken), move, payment, charge, reversal. Command Center: "Expected arrivals" counts every arriving reservation (with "n without a room"); the room panel shows guest, dates, tonight's rate and balance with a link to the stay. EN/TR complete. Playwright (fresh demo hotel): F-1, F-4 (two contexts, exactly one booking), F-5 (5 steps, one room charge per stay, second run refused); axe on every new page incl. the walk-in dialog. Not in 1.13: the QR of F-1 (guest access, 3.1), reservation history (no history read model yet), drag-and-drop assignment. Open: the staff app's initial bundle was already above the 500 kB warning budget before this task (575 kB on main, +17 kB here); F-5 advances the business date, so a second E2E run on the same day needs a fresh database.

**Phase exit**: full guest lifecycle from booking to check-out with correct folio works in UI and tests.

## Phase 2 — Live Operations & Demo → v0.1 (weeks 11–16)

| # | Task | Acceptance criteria |
|---|---|---|
| 2.1 | ☑ Housekeeping core | Cleanliness dimension; H1–H3; departure tasks from `stay-checked-out` (idempotent); stayover tasks generated daily. **Connect FrontDesk's room readiness port** (F1 dirty-room warning): add the sync query FrontDesk → Housekeeping (modules.md §3); the check logic is tested since 1.8 with a fake (owner, 2026-12-13) |
| 2.2 | ☑ Housekeeping UI | Mobile "My tasks" with priority order, start/complete, supervisor assignment and inspection; works at 360 px width |
| 2.3 | ☑ Maintenance core | Work orders; OOO/OOS with periods; M1–M5 incl. conflicts → `inventory-conflict-detected`. **Connect FrontDesk's room readiness port** (M4 check-in block): add the sync query FrontDesk → Maintenance (modules.md §3); the check logic is tested since 1.8 with a fake (owner, 2026-12-13) |
| 2.4 | ☑ Maintenance UI | My/all work orders; OOO management with conflict list |
| 2.5 | ☑ Live Room Board | Insights projection from 4 dimensions; board UI with floor grid, filters, room drawer; remote change visible < 1 s (measured in Playwright) |
| 2.6 | ☑ Ops Timeline (basic) | Projection + live feed for `TL` events; human-readable summaries in EN/TR |
| 2.7 | ☑ Notifications (basic) | In-app notifications for assignments and conflicts; bell + panel |
| 2.8 | ☑ Realtime resync | Reconnect → stores resync; test drops connection, publishes events, verifies state |
| 2.9 | ☑ Demo sandboxes | Clone template + sibling in < 2 s (measured); TTL + cleanup; IP and global limits; T6 tests; rate limiting of login and refresh; audit entries for tenant-less security events (login, impersonation, export) (added by owner, 2026-12-12); tenant accent colour as a tenant setting, returned in the session response and applied through the 0.12b accent mechanism (contrast-validated), template and sibling seeded with different accents (added by owner, 2026-12-14) |
| 2.10 | ☑ Demo auth & shell | Role switch issues real JWTs (ADR-0007); demo shell with role bar, multi-panel (presets: "Check-out → housekeeping", "Out-of-order conflict"), guided tour, expiry banner/reset |
| 2.11 | ☑ Isolation playground | Cross-tenant attempt UI, RLS diagnostic (demo-only), CI badge with endpoint count; Harbor City Hotel is shown in its own accent colour so the two hotels are visibly separate at first glance (added by owner, 2026-12-14) |
| 2.12 | ☑ Polish pass | Empty/loading/error states, dark mode check, accessibility check (axe) on key screens, TR translations complete |
| 2.13 | ☑ Landing v1 | Prerendered landing with hero, video, features, Engineering Deep Dive, roadmap; Lighthouse ≥ 90/95. |
| 2.14 | ☑ E2E + media | Playwright F-1…F-5, F-11 green; scripted GIF/video recording. |
| 2.15 | ☑ Release v0.1 | Tag, changelog, README complete, hosted demo or video-first fallback (Q10), article: "Multi-tenant isolation in depth: EF Core filters + PostgreSQL RLS". *Hosted demo pending server capacity (the video-first fallback of Q10 is live: README and landing page). The article is drafted in `docs/articles/multi-tenant-isolation-in-depth.md`; the owner edits and publishes it.* |

**Note for 2.1 (2026-12-13):** Housekeeping module (schema `housekeeping`): cleanliness dimension (H2, new rooms and the template start `Clean`), departure tasks from `stay-checked-out` and room moves (H1, unique per stay and room), stayovers generated when the business date advances (owner: from `business-date-advanced`, one per in-house stay and date, Housekeeping keeps an in-house copy from FrontDesk's events), claim/assign/start/complete (H3, first claim wins on `xmin`), inspection (failed → `Dirty` + touch-up for the same housekeeper, owner). Simple priority: type + VIP; "arrival today" moves to 2.2 (owner). FrontDesk's readiness port now queries Housekeeping (F1); `PropertySettingsInfo.InspectionRequired` added. Fixed on the way: a check-out right after the check-in raced Billing's folio-opening consumer and answered 500.

**Note for 2.3 (2026-12-13):** Maintenance module (schema `maintenance`): work orders (report, assign, start, complete — completion never returns the room, owner) and OOO/OOS periods (OOO needs an end, OOS may be open-ended, owner; no overlap per room, `EXCLUDE` guard; start ≥ business date from a local copy). Reservations keeps `room_blocks` from `room-operational-status-changed`: M1 `out_of_order` per night, M2 conflicts for OOO (critical) **and OOS (warning)** via `reason` (owner; business-rules.md M2 updated), M3 no new assignment/suggestion/extension into a blocked period, M5 remaining nights given back; reservation segments show `blockedBy` (derived, owner). FrontDesk's readiness port asks Maintenance on the business date (M4).

**Note for 2.5 (2026-12-13):** backend done (owner: screens later) — Insights module (schema `insights`) with the board projection from the four dimensions' events, flags `arrivalToday`/`departureToday`/`Vip`/`Conflict` for the business date, its own per-property sequence, `GET /api/insights/room-board` and `insights.room-board-changed` to the board group. Owner decisions: room catalog from events only, so the dev and test seeds write the board rows the structure events would have built; new event `reservations.room-unassigned` for the arrival flag; realtime hints leave after the commit (`DbSession.AfterCommitAsync`). A SignalR test measures < 1 s from check-in to the hint; the Playwright measurement comes with the board UI. Open: board UI (floor grid, filters, room drawer).

**Note for 2.5/2.6 screens (2026-12-14):** Command Center (home, replaces the empty dashboard), Room Board (filters by floor, room type and each dimension; room panel from the end side) and Ops Timeline (live feed, area/room filters, `afterSequence` catch-up, EN/TR summaries) in `libs/staff/feature-operations` + `data-access-operations`; header with business date, property time zone and local clock (`GET /api/business-day` gained `timeZoneId`, additive). Live cell highlight respects reduced motion; board, timeline and business date resync after a reconnect. Pages and menu items follow permissions (`hk.board.view`, `timeline.view`) and need a selected property. Playwright: check-out in another session visible 85 ms after the commit (202 ms from the request), resync after a dropped WebSocket; axe (light/dark, 1440/360 px) 0 serious. Token fixes for AA (owner): `--color-live` and the light `--color-clean-clean` text to `#2A744A`. Dev seed (owner): the receptionist works only at Aurora Boutique Hotel and lands there; the owner covers the picker. Seed realism: every room starts vacant and clean, no OOO/OOS, no privacy states — reported, demo data comes with 2.9. Screenshots and the comparison with mockup 05: `docs/design/screenshots/`.

**Note for 2.8 (verified 2026-12-22):** done as part of 2.5–2.7, not ticked at the time. `RealtimeConnection` (`libs/shared/realtime/src/lib/realtime-connection.ts`) runs the `onReconnected` callbacks after SignalR's automatic reconnect and after a full restart with backoff; every live store registers one — room board and business date reload, the timeline catches up with `afterSequence`, front desk, housekeeping, maintenance and notification stores reload. Tests: unit `realtime-connection.spec.ts` (`automatic_reconnect_shows_reconnecting_and_triggers_resync`, `closed_connection_is_restarted_with_backoff_then_resyncs`) and `data-access-operations/src/lib/stores.spec.ts` (board resync, timeline catch-up); Playwright `live-board.spec.ts` "after the connection drops and returns, the board catches up with what it missed" cuts the hub's WebSocket and negotiation, checks a guest in through the API while offline, asserts the board did not change, restores the connection and asserts the room is shown occupied.

**Note for 2.13 (2026-12-22):** `apps/landing`, one page prerendered at build time (`outputMode: static`; Q14 resolved, new packages `@angular/ssr`, `@angular/platform-server`, `@lhci/cli`, owner) without router or HTTP; hydration only. Sections as the owner specified: hero (demo button from `LANDING_SETTINGS.demoUrl`, "Live demo coming soon" and disabled while unset; source link), four product blocks with real screenshots (Command Center, front desk, housekeeping on the phone, night audit — the night audit shots are new, taken last by the Screenshots workflow), "How it's built" (six decisions with ADR/doc links), the name line, footer (licence, author, GitHub; LinkedIn shown once `linkedInUrl` is set). Head (title, description, Open Graph, Twitter, canonical) from `PRODUCT_NAME` / `PRODUCT_SITE_URL` in the prerendered HTML; `robots.txt` and `sitemap.xml` written from `PRODUCT_SITE_URL` before each build; the preview image and the WebP screenshots come from `tools/landing/make-landing-images.mjs`. Owner decision: `/` belongs to the landing page, the staff home moved to `/command-center` (nginx serves `landing.html` for exactly `/`; the web image builds both apps and refuses clashing files). Tests: landing unit tests; E2E `landing.spec.ts` (prerendered head without JS, robots/sitemap, disabled demo button, no foreign request/cookie/storage, staff paths unchanged, axe light/dark at 1440/360 px with **every** violation failing, no horizontal overflow); Lighthouse CI in the E2E workflow (performance, accessibility, SEO ≥ 95, median of 3 mobile runs). Break attempt: without the images' alt text and with the product headings as `h4`, axe reported `image-alt` and `heading-order`; the second is "moderate" and would pass the staff screens' serious-only gate — hence the stricter mode for this page. **Finished 2026-12-23:** the product video (from 2.14's recording) in its own section after the hero — self-hosted under `/video/` (nginx: `video/mp4` with range requests, `text/vtt`, `image/webp`; not `/media/`, where the Angular build puts its fonts), `preload="none"`, `controls`, `muted`, `playsinline`, WebP poster, English captions track (`product-video.en.vtt`, the video's own captions); the landing page's copy is made by `tools/landing/make-landing-images.mjs --media-only`, which the Media workflow runs before committing new media. "What's next" lists v0.2–v1.0 in one line each from release-scope.md, no dates, with a link to this roadmap. The Screenshots workflow shoots the whole landing page in light and dark at 1440 and 360 px. Tests: unit (video attributes, releases without dates), E2E (the MP4 is not fetched before play, poster fetched, range request → 206 `video/mp4`, captions `text/vtt`), axe and Lighthouse as before.

**Note for 2.14 — media (2026-12-23):** the manual **Media** workflow (`.github/workflows/media.yml`) records the product video on the hosted demo's own stack (`compose.production.yml` + `compose.demo.yml`, images built from the commit): `frontend/tools/media/record-demo.mjs` creates one sandbox (as "Start the demo" does), signs each role in through the demo's role switch and records every screen in its own browser context — (a) Command Center (general manager), (b) live sync: the housekeeper's phone (second context, 360 px) takes, starts and completes a task while the receptionist's Room Board beside it changes Dirty → Cleaning → Clean, (c) a check-in from the arrivals list (assign the first suggested room, check in, the room occupied on the board), (d) the night audit (front office manager) moving the business date. Pointer, tap rings, one-line captions and title/end cards are drawn in the page with the design tokens; the product name comes from `product.ts`. ffmpeg cuts the scenes on the wall clock and writes `docs/media/`: `product-video.mp4` (H.264, ~62 s, < 8 MB, lowest CRF that fits), poster, `product-video.en.vtt` (the same captions), `live-sync.gif`, `check-in.gif`, `night-audit.gif` (< 3 MB each, width and frame rate stepped down until they fit). A dispatch opens a pull request with the files; a pull request touching the script records only. Break attempt: with the night audit button's name wrong, the run failed at that step with Playwright's timeout, nothing was encoded, no media artifact and no pull request.

**Note for 2.12 — axe in CI (owner, 2026-12-14, ahead of 2.12):** `@axe-core/playwright` (MPL-2.0, Q17) runs in the E2E workflow: `apps/staff-e2e/src/accessibility.spec.ts` checks login, Command Center, Room Board (with the room panel), Ops Timeline, the mobile navigation drawer and the property picker in light and dark at 1440 and 360 px; a violation of impact serious or critical fails CI. Every new screen adds itself to that spec (shared helper `support/axe.ts`). The rest of 2.12 (empty/loading/error states, TR completeness) stays in 2.12.

**Note for 2.12 (2026-12-16):** every screen checked in Turkish, light/dark, at 1440 and 360 px, and with the API failing, hanging and the connection lost (screenshots: the manual "Screenshots" workflow runs `frontend/tools/screenshots/take-screenshots.mjs` on a freshly seeded stack and uploads them as an artifact; they go to `docs/design/screenshots/` in a follow-up PR). Found and fixed: (1) when the business date could not be loaded, Front Desk, Availability, Reservations and the Night Audit waited forever (skeleton, "—") — `BusinessDayStore.failed` with a retry every 15 s, and a load error on those pages; (2) a reservation, stay or work order that failed to load (503) was shown as "not found" — only a 404 is (`isNotFound`); (3) error states without a retry (Reservations, the folio, Housekeeping and Maintenance lists) — one pattern, `hos-load-error`, or a retry in the phone empty state; (4) no offline state — a banner under the header when the live connection has been down for 5 s or the browser is offline; (5) at 360 px the header was 23 px wider than the screen (the account button was cut off), inside the demo's phone panels 41 px — smaller wordmark and gaps, the theme switch moves into the account menu below 640 px; (6) the demo shell on a phone used half the screen for its bars — role and preset bars are one scrollable row each; (7) icons in text buttons touched their label — `matButtonIcon` + the spacing Material gives its own icons. TR: no key was missing; a unit test now guards it (same keys and parameters, nothing identical to EN except the trade abbreviations), and an E2E pass over the Turkish front office screens checks that no key or English UI word is shown. Not changed (reported): the demo data's own texts (work order descriptions, guest names) are English in both languages — they are the hotel's data, not UI; native date inputs follow the browser's locale. Local E2E (owner): `npm run e2e:clean` runs the suite on a clean compose project of its own (README).

**Note for 2.6 (2026-12-13):** backend done (owner: screens later) — Insights' timeline projection of every v0.1 TL event with its own per-property sequence (allocated in commit order), `GET /api/insights/timeline` with `afterSequence` catch-up and `resetRequired`, live feed `insights.timeline-entry-added` to `timeline.view` holders, 90-day retention job. Summaries are an i18n key (`timeline.<event type>`) plus arguments (owner): the EN/TR texts are written with the timeline screen. Open: timeline UI and its EN/TR translations. Fixed on the way (found by CI between 21:00 and 24:00 UTC): before a business date was known the board used the UTC date; Insights now keeps the property's time zone from `property.settings-changed` (`timeZoneId`, additive).

**Note for 2.2 — ETA in the priority (owner, 2026-12-14):** reservations carry an optional `expectedArrivalTime` since the demo template seed. The housekeeping priority uses it: among rooms with an arrival today, the one whose guest is expected soonest comes first (H5 v0.1 "arrival today" with ETA). Housekeeping receives it additively in the reservation events (or its arrival copy).

**Note for 2.5 — rack redesign (owner, 2026-12-14):** "colour = meaning" (design-tokens.md §6): normal states quiet (Clean neutral, Inspected one light neutral accent), coloured stripe/icon only for Dirty, Cleaning, OOO, OOS, DND, MUR; filled background only for OOO; equal-height cells with short labels and corner icons (due in/out, VIP, conflict); full state in tooltip and accessible name. *Requires attention* shows the ETA of dirty arrivals and marks them overdue: `reservations.room-assigned` carries `expectedArrivalTime` (additive), Insights keeps it per arrival and the board entry returns it (`expectedArrivalTime`, additive). Screenshots retaken (`docs/design/screenshots/`), axe 0 serious.

**Note for 2.2, 2.4, 2.7 (2026-12-15):** one PR (owner). **2.2** — Housekeeping keeps a copy of today's arrivals with the ETA (`room-assigned`, additive `expectedArrivalTime`; check-in leaves a tombstone, because FrontDesk's and Reservations' outboxes are processed independently) and its own business-date copy; the list score adds +30 for a room expecting a guest today, then the earliest ETA. Screens: **My tasks** (phone, 360 px, one ≥ 44 px button per card: take/start/complete — swipe deferred, owner) and **Tasks & inspection** (assign, pass/fail with notes). **2.4** — **Work orders** (mine/all, assign, report), **work order detail** (phone), **Out of order & service** (periods with their affected reservations from the new `GET /api/reservations/room-conflicts`, block a room, return to service). **Assignee check (owner):** Housekeeping and Maintenance ask Identity (`IIdentityApi`, new sync edges Housekeeping/Maintenance → Identity) whether the assignee holds the executing permission in this tenant and property — otherwise 422; assignee lists for supervisors. New event `maintenance.work-order-assigned`. Realtime department groups (deferred from 0.11b) with `housekeeping.tasks-changed` / `maintenance.work-orders-changed` hints. **2.7** — new module Notifications (schema `notifications`): recipients by permission (owner), bell + panel, `notifications.view` for every staff role; kinds: task/work order assigned, conflict (critical for OOO), room ready for today's arrival (`readyForArrival` on `room-cleanliness-changed`), return to service? (`openPeriodId` on `work-order-completed`, note a), long open-ended OOS (`room-out-of-service-prolonged` at the night audit, property setting `oosWarningDays` default 7, note b). Playwright F-2 (check-out → phone task at the top → take/start/complete → inspection → board Inspected + "room ready" in the bell) and F-3 (block as MTS → affected reservation listed → bell → reservation → reassign → conflict gone); axe on every new screen. Fixed on the way: a notification opened from the panel left the menu over the page.

**Note for 2.11 (2026-12-15):** playground as in demo-and-simulation.md §5; the RLS diagnostic is catalog-driven like the clone (no module table named in Platform code) and leaves out `identity.users` (global by design). The isolation numbers are a committed JSON the suite rewrites on request and checks on every run — the README badge (shields.io dynamic JSON) and the playground read it, which closes the note of 0.13. Found on the way: a role switch racing a reset answered 500 (session insert for a just-deleted user) — the switch key-share locks its user and `platform.delete_demo_tenant` locks the users first (new migration); the shell's reset now swaps the sandbox only once the new one exists. F-11 is complete (start → tour → panels → roles → presets → reset → playground).

**Note for 2.10 (2026-12-15):** the role switch is Identity's fifth tenant-less sign-in request (T7 extended, architecture test updated): real session and access token, **no refresh token** — panels share one browser and its refresh cookie, so each panel renews by switching again with the sandbox's demo token (header `X-Demo-Token`, never in a URL). Panels learn their role from `?demoPanel=Role:Hotel` on first load and keep it in `window.name` (an iframe's name attribute set by Angular arrives too late for the app inside). nginx: same-origin framing only. Presets as in demo-and-simulation.md §4; the out-of-order preset uses the manager (TEC cannot block rooms). F-11 covers start → tour → panels → role bar → presets → reset and the phone tabs; the playground part comes with 2.11.

**Note for 2.9 (2026-12-15):** owner decisions — frozen templates (the seed copies each demo hotel once right after a fresh seed; sandboxes shift its dates to today, so the exact picture is guaranteed), Harbor City Hotel as its own small template played through the API, TEC and GM users for the role switch. Design in ADR-0018: catalog-driven clone under RLS as `hos_app`, per-clone uuid prefix instead of an id map (the map made the clone 2.1 s), template rows staged once when frozen (0.8–1.0 s for both hotels in the compose stack; < 2 s asserted in `DemoTemplateSeedTests`), deletion through the guarded definer `platform.delete_demo_tenant`, tenant-less registry on `hos_platform`. Also: tenant accent colours (`platform.tenants.accent_*`, session response, applied in the staff app; Aurora bronze, Harbor blue), per-IP rate limits for login/refresh/new sandboxes with forwarded headers from a trusted proxy, `audit.security_events` for login, refresh reuse and sandbox creation/deletion. Impersonation and export events wait for those features. Open for 2.10: the role switch on the sandbox's token.

**Note for 2.9 — template data ahead (owner, 2026-12-14):** the template hotel's data is no longer to be written here: the `seed-demo` process mode creates it through the real API (demo-and-simulation.md §6a, `DemoTemplateSeedTests`). In the dev environment the figures drift from the design brief as days pass (accepted by the owner); **the exact picture of design-tokens.md §6 is guaranteed by the sandboxes**: clone the template and shift its dates so that the sandbox's "today" is the template's seed day (data-and-persistence.md §7). Still in 2.9: cloning, TTL/cleanup, limits, T6, the accent colour.

**Note for 2.7 (owner, 2026-12-13):** besides assignments and conflicts — (a) when a work order linked to an out-of-order/out-of-service period is completed, MTS gets a notification / "Requires attention" entry asking whether to return the room to service (Maintenance never returns it automatically, task 2.3); (b) a warning for open-ended OOS periods that have lasted longer than a property threshold (X days).

**Note for 2.15 — release (2026-12-23):** v0.1.0 tagged on main after the release PR; the GitHub Release carries the changelog section (generated from the merged pull requests by `frontend/tools/changelog/changelog-from-prs.mjs`, grouped into features, fixes, infrastructure and docs) and the product video. The tag ran the Images workflow, which pushed `hos-api` and `hos-web` `0.1.0`, `0.1` and `latest` for linux/amd64 and linux/arm64. README rewritten for the release (pitch, the three GIFs, key features, architecture with the ADRs, run locally in three commands, local demo accounts, test strategy, licence). Open: the hosted demo (server capacity) and the article.

**Note — patch release v0.1.1 (2026-12-23):** the fixes and the guarded room deactivation merged after v0.1.0 (#70–#73: early check-out frees the night at once, ADR-0020; live housekeeping arrival hints; room deactivation refused while the room is occupied or booked, ADR-0021) released as v0.1.1 with the same process: changelog section from the merged pull requests, tag on main, GitHub Release, images `0.1.1` from the Images workflow.

**Note for 2.15 — article (2026-12-23):** draft of "Multi-tenant isolation in depth" in `docs/articles/` for dev.to and LinkedIn: the threat, the four layers (EF Core filters, forced RLS, `NOBYPASSRLS` roles, `SET LOCAL` per transaction), `SECURITY DEFINER` hardening, and the proof (catalog tests, pool test, the endpoint suite, break attempts), with code quoted from tag v0.1.1. Not published; the owner edits it in their own voice first.

**Note for 2.15 — hosted demo (owner, 2026-12-17):** a third environment `Demo` (compose.demo.yml) with the sandbox limits enforced at start-up, a permanent demo notice in the UI, and a one-shot `seed-templates` step that loads the committed template snapshot (synthetic data, never in an image) after the migrator; dates move per sandbox. Production stays demo-free (deployment.md §4).

**Note for 2.15 — production migration step (owner, 2026-12-12; done 2026-12-17, deployment.md):** migrations run at startup only in development and tests (`Database:MigrateOnStartup`, role `hos_migrator`). Before the first hosted deployment, add a dedicated migration step that runs as `hos_migrator` before the API starts (e.g. a one-shot `migrate` container/job or an idempotent SQL bundle from `dotnet ef migrations bundle`), keeps the migrator credential out of the API's environment, and fails the deployment on error (`data-and-persistence.md` §1, ADR-0012).

**v0.1 exit**: start applying to companies.

## Phase 3 — Guest Experience → v0.2 (weeks 17–25)

| # | Task | Acceptance criteria |
|---|---|---|
| 3.1 | ☑ Guest access | G1–G4; check-in QR and static room QR with verification; revocation on check-out tested |
| 3.2 | ☑ Guest app shell | Home, hotel info, language switch at runtime, RTL for Arabic; initial JS < 200 kB gzip |
| 3.3 | ☑ GuestServices | Requests, routing (S6), SLA (S1–S3), escalations, privacy dimension (DND/MUR) with HK reactions (H4); **request-driven housekeeping tasks** and **smarter priority (early check-in requests)** (release-scope v0.2; added by owner, 2026-12-24) |
| 3.4 | ☑ Dining | Menus (i18n), orders (D1–D5), KDS, runner flow, stock with atomic decrement, low-stock events |
| 3.5 | ☑ Billing integration | Charge on delivery, reversal on post-charge cancellation; live update on guest bill |
| 3.6 | ☑ Translation | `IAiProvider.TranslateAsync`; simulated + Gemini; async fill-in; cache; original/translated toggle. **Owner, 2026-12-24 (from 3.7):** a guest's text goes to an AI provider only with their AiProcessing consent (`IGuestsApi.AllowsAiProcessingAsync`, opt-in); test that a guest without it never reaches the provider |
| 3.7 | ☑ Guests | Preferences, consents, stay history; department-limited views (matrix note 7) |
| 3.8 | ☑ Invitations & password reset | Email via adapter (Mailpit in dev); invitation acceptance flow |
| 3.9 | ☑ Notifications & handover | Full notification center; shift handover with open items and acknowledgement |
| 3.10 | ☑ Maintenance photos | `IFileStorage` with tenant prefixes (T5) and signed URLs |
| 3.11 | ☑ Simulator v1 | Virtual clock, scenarios "Busy morning", "Room service evening", "Broken AC"; speed control; deterministic replay test; nightly CI run. **Core exists since 2026-12-14 (owner):** `HospitalityOS.Simulation` — `VirtualClock`, `SimulationApi` (actors on the real endpoints), `OutboxQuiescence`, `HotelOperations`; build the scenarios on it and add the per-tenant clock for demo tenants (demo-and-simulation.md §6a) |
| 3.12 | ☑ UI | Guest app pages, KDS, Service, F&B management, requests queue, new demo presets |
| 3.13 | ☑ Release v0.2 | F-6, F-7 green; article: "Event-driven hotel: outbox, inbox and realtime without a broker" |

**Note for 3.13 (2026-12-26):** owner brief: guest-facing TR strings exported for review (`docs/i18n/tr-guest-review.md`, key | EN | TR: the 148 guest-app strings and the room QR card line; staff strings later); the missing **F-7** E2E (`f7-request-sla-escalation.spec.ts`, run in E2E shuffled); the landing page's "What's next" for v0.3–v1.0; the article draft `docs/articles/outbox-inbox-realtime-without-a-broker.md` (not published); ADR-0032 notes that the in-memory timelines assume one API instance. Merge and tag `v0.2.0` after the owner's review of the TR strings. Claude's choices (for review): F-7 runs in a demo sandbox with the "Room service evening" scenario driving the clock at 60× (it never touches the demo guest), stopped once the escalation is seen; the demo role switch gained `MaintenanceSupervisor` (not on the role bar); the translation is checked in the maintenance supervisor's queue, since technicians have no access to the queue and work orders keep the original text. Owner review (2026-12-26): the translation in the supervisor's queue is accepted for now (work orders → 4.10); the guest app installs as "Tonoz"; the TR guest strings are reviewed and corrected; before the release the simulator was fixed never to touch the demo guest's stay (ADR-0032 §4 amended) and the root cause of the "folio not opened within 60 s" flake was fixed in the outbox processor (a stopping processor kept its claims for the 1-minute lease; messaging-and-consistency.md §3). Second owner review (2026-12-26): the pin is stored in the database (`platform.demo_guest_stays`, test: API restart between two runs keeps the same stay); the GitHub Release for v0.2.0 is created like v0.1.0; a v0.2 video and GIFs follow in a separate PR. **Released 2026-12-26:** PR #102 squash-merged after green CI, `v0.2.0` tagged on main (the tag runs the Images workflow: `hos-api`/`hos-web` `0.2.0`, `0.2`, `latest`); changelog section [0.2.0]; GitHub Release with the changelog section; the article stays a draft until the owner publishes it.
**Follow-up to 3.7 — consent ordering (owner, 2026-12-26):** consents are a legal record, so "latest wins" (GU4) is the highest `guests.consents.sequence` (`bigint GENERATED ALWAYS AS IDENTITY`), never the timestamp; existing rows were numbered by (time, id) in the migration, so no shown consent changed. The guest page has a consent history in that order. Tested with a frozen clock: twelve decisions by reception and the guest in parallel at one instant resolve to the highest sequence, the history lists them in sequence order, repeated reads agree. Claude's choices (for review): one sequence for the table (not per guest); the history in the front-office view only (collapsed under the consents).
**Follow-up to 3.9 — open-items rebuild (owner, 2026-12-26):** ADR-0031 amendment. `RebuildOpenItems` (manual property job, process mode `rebuild-open-items`, deploy step 2a) builds the handover's open items from the current state of requests, orders, late charges and work orders through four `I…OpenWork` query contracts — the Insights-rebuild kind of orchestrator, the only synchronous use of those modules by Notifications. Tested: items written straight into the four modules (no events, as before 3.9) appear after the rebuild, a stale open item is closed, a second run changes no row; the process mode on a migrated database with both demo templates exits 0 twice with identical rows. Claude's choices (for review): convergent (adds, reopens, closes) rather than add-only; properties listed from `property.rooms`; new `AddManualPropertyJob` (never scheduled) instead of a separate runner; the rebuild is not needed in Demo.
**Note for 3.12 (2026-12-26):** owner brief: everything deferred to 3.12 — SLA/routing settings, menu, stock and loss screens, Ops Timeline texts for the new events, the guest role in the demo role switcher, v0.2 demo presets, the room QR card / room settings screen; design tokens, every new page in the axe suite, 360 px and dark mode; screenshots retaken; the landing page's product section if a v0.2 screen is a better showcase. Built: Settings → **SLA & routing** and **Rooms & QR cards** (rotate with a warning, printable card shown once), Room service → **Menu**, **Stock**, **Losses**; the Ops Timeline consumes the 17 v0.2 TL events (payload allow-list extended; guest texts, reasons and notes excluded) with EN/TR texts, variants (no room, after SLA, unbilled food) and filters; demo role bar gains housekeeping supervisor, kitchen, runner, F&B manager (role switch) and **Guest** (check-in QR card + link to the guest app in a new tab); presets "Guest requests", "Room service", "Shift handover", each suggesting its simulator scenario. Tested: role switch for the new roles, demo guest access (first in-house stay, only with the sandbox's token), axe on every new page at 1440/360 px light/dark, F-12 E2E (guest card, room service preset). Claude's choices (for review): the guest app is opened in a new tab and never framed (its `frame-ancestors 'none'` stays); new pages live in the staff shell under Settings and Room service; the losses page next to the F&B report (which keeps its list); a new dish is priced in the menu's currency; `identity.staff-*` and `simulation.run-*` stay off the timeline (not published).
**Note for 3.11 (2026-12-26):** ADR-0032. Owner brief: three scenarios, a virtual clock per demo tenant, speed control, deterministic replay, nightly CI; scenarios use the v0.2 features; the clock never in Production. Built: `TenantAwareClock` over the platform clock with per-tenant timelines (`DemoClocks`) registered only with demo sandboxes; `PlatformClock` for tokens, signed links, sandbox expiry and outbox due times; scenarios "Busy morning", "Room service evening", "Broken AC" acting through the real endpoints as the sandbox's staff (`IDemoActorSessions`, Identity) and in-house guests (check-in QR); visitor endpoints under `/api/demo/sandboxes/{id}/simulation` (start, speed 1/10/60, pause, finish now, stop); `X-Hotel-Time` on a simulated hotel's responses; nightly workflow "Simulation (nightly)". Break attempts as tests: two sandboxes at 60× and 10× (and a pause) never move each other's clocks; every scenario replayed with the same seed in two sandboxes gives identical step logs; a hotel's tenant and a demo template are refused by Platform, by Identity (no session for any role) and by the run, and get no clock; Production has no timeline, no runs and no simulation route. Claude's choices (for review): C# scenarios instead of YAML; timelines in memory (a restart falls back to platform time); a timeline never falls behind platform time; the first in-house stay is left to the demo's guest role; staff actors are the first seeded user per role; "finish now" as the replay mechanism.
**Note for 3.9 (2026-12-26):** ADR-0031. Owner brief: an approved shift handover listing open requests, orders, late charges and work orders; a handover approved twice, or by someone without the permission, is refused (N1, tested — also two approvals at the same moment). Claude's choices (for review): open items as a read model kept from the four modules' events in Notifications (no new synchronous dependency; items opened before deployment are not listed); one handover per property with shift (Morning/Evening/Night) and a note, a snapshot of the open items that later marks items done; new permission `handover.approve` (operational: GM, FDM, HKS, MTS, FBM), never one's own handover; approvers told when one is posted, the author when it is approved; `notifications.handover-posted` not published yet (no consumer); notification center paging 30 at a time with "unread only"; notifications older than 90 days deleted daily. UI: **Shift handover** (list, prepare, detail, approve) and **Notifications** pages, "See all notifications" in the bell.
**Note for 3.6 (2026-12-26):** new module Concierge (docs/03-modules/concierge.md, ADR-0030; Q21). Owner decisions: simulated provider by default, the Gemini adapter behind configuration tested against a fake HTTP handler (no key, no real call); a guest's text reaches a provider only with their AiProcessing consent (A8). Claude's choices (for review): guest-app requests only (order notes and chat with the concierge, v0.3); translation in a property job every 5 s fed by a consumer — never in the consumer itself (one outbox loop per module); into the property's default language (`en`/`tr`, else English); redaction of e-mail, phone, card and document numbers before any provider (names in 4.3); cache per tenant and property, redacted, 30 days; 8 s timeout, two retries (30 s, 60 s), then "unavailable"; the result in its own table `guestservices.request_translations`; the Demo environment refuses any provider but the simulated one; `Ai:Gemini:Model` default `gemini-2.5-flash`. Break attempts as tests: no consent (none, withdrawn) → a recording provider is never called; provider error and 200 ms timeout → the request is accepted at once and shows its original, `Unavailable` after three attempts; the same text twice → one call, the same translation; another tenant's identical text → asked again, A's translation never served. UI: translation with **Show original** in the staff Guest requests queue (simulated translations labelled).

**Note for 3.4 (2026-12-25):** new module Dining (docs/03-modules/dining.md, ADR-0027). Owner decisions: stock is **reserved at placement** (D2 amended) with an atomic conditional decrement, and an order nobody accepts is rejected after the outlet's timeout (default 15 min, D6) with its stock back; the order snapshots the guest's **food allergies** through a new query edge Dining → Guests (`GetFoodNeedsAsync`), shown in full on the kitchen ticket and the runner card, never the name, cleared after 30 days or at erasure (D7); allergens are the **14 EU codes** (+ `Other` with its text), food allergies in Guests gained an optional code, the guest menu always asks to tell staff and confirms a dish with a coded allergen (never blocked, no mark never means safe); the order keeps its business date, the charge is posted on delivery on the open day (D8; charge on delivery done here, reversal and the live guest bill stay in 3.5); check-out does not wait — open orders are cancelled, prepared food is an unbilled loss for the F&B manager, the check-out dialog warns first; outlets live in Dining; the runner's limit became two permissions, `orders.prepare` (FBM, KIT) and `orders.deliver` (FBM, KIT, SRV), replacing `orders.update-status`. UI now: guest Room service page (5 languages), Kitchen display, Runner list, check-out warning, EU allergen on food allergies; menus seeded for both demo hotels with kitchen@, runner@, fb.manager@ users. Menu/stock/losses screens, demo presets and Ops Timeline texts for orders stay in 3.12.

**Note for 3.5 (2026-12-26):** owner brief: charge on delivery, reversal when a delivered order is cancelled, the guest's bill live — plus **late charges** (B7, ADR-0028): a delivery charge reaching Billing after check-out never ends in the failed events; it goes to the stay's late charges account (the closed folio stays closed), shown in the front desk's **Late charges** list (settle or write off, once, both audited) and on the F&B manager's new **F&B report**. Posting and the check-out's close serialise on the folio's row lock, so each charge lands exactly once (tested as a race of six stays). Claude's choices (listed for review): insert-only late charges with one resolution each, write-off under `folio.reverse` and the B6 limit, a late **credit** when a charge already on a closed folio is cancelled, the new permission `orders.cancel-delivered` (GM, FBM), the F&B report with unbilled food, late room-service charges and "cancel and refund" on recent deliveries, reception notified of each late charge, the stay page's folio live too. UI: guest **My bill** (5 languages, live), staff **Late charges** and **F&B report**.

**Note for 3.10 (2026-12-26):** as decided in Q13 (ADR-0029): `IFileStorage` on the Docker volume `files`, keys `tenants/{tid}/properties/{pid}/maintenance/work-orders/{id}/{photo}.jpg`, signed URLs (`GET /api/files`, HMAC-SHA256 over key and expiry, 10 minutes), every upload checked by magic bytes (JPEG, PNG, WebP only) and pixel count, then re-encoded with SkiaSharp (EXIF/GPS/XMP gone, orientation applied, longest edge 1600 px). Claude's choices (for review): the URL key is derived from the JWT signing key with HKDF (no new secret), 10 MB upload limit, six photos per work order, photos cannot be deleted (evidence; the table is insert-only), the reporter, the assignee and supervisors add and see photos (`workorders.create` + resource check), the raw image as the request body instead of multipart, readiness fails without the native image library. Break attempts as tests: another tenant's photo (404 for its URL, 403 for a forged URL), tampered key, expiry or signature, an expired URL (fake clock), text named .jpg, PNG magic with garbage, SVG with a script (415 when declared as SVG, 422 when declared as PNG), above the limit, more pixels than allowed (unit test); the test reads the stored bytes and finds no EXIF GPS. UI: photo on **Report issue** (camera on phones), photos on the work order detail.
**Review of 3.5 and 3.10 (owner, 2026-12-26):** all of Claude's choices accepted except: (1) photos — technicians and reporters cannot delete, a manager with the sensitive permission `workorders.photos.delete` (GM, MTS ◆) deletes one with a reason (audited deletion record), and photos are deleted automatically 12 months after the work order was completed (property job, daily); GDPR erasure must be possible (ADR-0029 §5, tested); (2) `orders.cancel-delivered` is a sensitive permission (it creates refunds), not an execution one; (3) ADR-0029 §7 says what a JWT key rotation does to signed photo URLs (they stop working, at most 10 minutes); (4) the isolation suite counts a check only when the request reached the tenant check — 400, 401, 415, framework 404s and permission/tenant gates are failures, not "no leak" (multi-tenancy.md §7).

**Note for 3.3 (2026-12-25):** new module GuestServices (docs/03-modules/guest-services.md, ADR-0026). Owner decisions: SLA in real minutes (working hours that pause it: Q24); escalation idempotent in the database (key request + level), swept every 30 s (the property-job scheduler gained per-job intervals); per-stay limit 5 / 15 min and 10 open, counted under a lock on the stay's gate row, staff not limited, a localised message in the guest app (S7); early check-in is a staff request for an arriving reservation — new query edge GuestServices → Reservations (`GetArrivalAsync`, no booker data) —, High priority, Housekeeping's +40 bonus follows the line's room at list time (appears on assignment, moves with a reassignment); DND does not interrupt a started task, "leave and come back later" is the housekeeper's audited choice, deferred stayovers expire under H6. New: `IFrontDeskApi` (in-house stay lookups), the guest hub `/hubs/guest` with stay groups, the guest services realtime group, board privacy (Insights), escalation and welfare notifications, request work orders (Maintenance). UI now (owner, 2026-12-25): guest app Requests page and room privacy card (5 languages), staff Guest requests queue (live, SLA countdowns, escalations), housekeeper DND badge and "leave and come back later", early check-in on the reservation; the SLA/routing settings screen, Ops Timeline texts for requests and demo presets stay in 3.12. Testing: CI shows the served OpenAPI document as an artifact when the contract is stale.

**Note — v0.2 decisions (owner, 2026-12-24):** e-mail Q11, file storage Q13, QR Q18, Arabic font Q19, PWA Q20 (ADR-0023), AI in v0.2 Q21, translations Q22 (open-questions.md, Resolved); hosted demo not part of v0.2 (Q10). The week estimates of this phase are not binding; tasks run in the order of this table.

**Note for 3.1 (2026-12-24):** guest access in **FrontDesk** next to the stay (ADR-0022 — Identity would have needed a synchronous edge back to FrontDesk, a cycle). Owner decisions: the tenant of a scanned secret is found through `hos_platform`'s column grant on exactly (key hash, `tenant_id`, `property_id`) — building block `TenantLocator`, modules register their table — and the exchange issues a **15-minute guest JWT** with its own audience; the scheme follows the path (`/api/guest/**`, `/hubs/guest` guests only). Owner additions: static room codes are 128 random bits stored only as SHA-256 (migration gives every room a new unknown code — old codes had been stored in clear and audited; `POST /api/rooms/{id}/qr-code` rotates and shows the code once); `access_token` is redacted from logs and traces (`SecretRedactionTests`); the guest app's CSP test comes with 3.2. Check-out revokes the tokens in its own transaction; reception can revoke them; per-room lock (5 failures/15 min) plus per-IP limits. Rule F2 updated: tokens are minted at the desk on demand (a hashed token cannot be shown later). Staff app: **Guest QR** and **End guest access** on the stay page (F-1 opens the QR). Not in 3.1: printable room cards and a rooms settings screen for the QR (later), the guest hub's stay groups (3.3), the demo role switch for guests (3.12).

**Follow-up to 3.1 (owner, 2026-12-24):** the check-in and walk-in dialogs open the guest QR by itself when they succeed (the token is minted then); a new check-in QR revokes the stay's previous one (`Replaced`), verified devices stay (ADR-0022 §8).
**Follow-up to 3.1 — room lock (owner, 2026-12-24):** the per-room verification lock (G4) does not touch the check-in QR or verified devices (tested); reception releases it from the stay (**Unlock room sign-in**, audited `GuestVerificationRelease`, `stays.check-in`).
**Clock audit (owner, 2026-12-24, after the Harbor "no in-house guests today" failure):** backend tests run on a fixed test clock (`TestClock`, also the API's `IClock` in `ApiFactory`, `@now` in seed SQL), `TestClockGuardTests` forbids the machine's clock in tests, and **Backend on awkward dates** runs the suite with the system date on a month end, a year end and a DST change day.

**Note for 3.8 (2026-12-24):** ADR-0024 — links as hashed 256-bit secrets in the fragment (invitations 7 days, reset 1 hour, a new reset link ends earlier ones), a bounded in-memory mail queue after the commit (MailKit; Mailpit in the dev compose file on :8025) with a delivery status per hash ("e-mail failed — resend"), existing accounts accept after the normal sign-in (one password surface), reset answers 202 for every e-mail (5/min per IP, 3/hour per account). Who invites whom per matrix note 1 plus "never an administrative or sensitive permission you lack" (`PermissionClassification`, every permission classified, tested); the owner alone may grant sensitive ones, each such invitation a security event (owner, 2026-12-25). Follow-up in open-questions (Q23): an account without active memberships cannot accept a new invitation. Staff app: forgot password, reset password, accept invitation, and Staff (invite, list with e-mail status, resend, withdraw). Production needs `HOS_STAFF_APP_URL` and `HOS_SMTP_*`.
**Note for 3.7 (2026-12-24):** new module Guests (ADR-0025). Owner decisions: the booker is linked to a profile in the booking transaction (Reservations → Guests), reused only when e-mail AND last name match, otherwise a new profile flagged as a possible duplicate (merge later); department views in one place (`GuestDataAudience`): housekeeping only room-tagged allergies and its preferences, F&B only food-tagged allergies and dietary needs, contact data and consents front office only (tested: HK cannot read food allergies, contact data or consents); consents opt-in, latest wins with source; AiProcessing gates AI (3.6 note); erasure covers profile, booker snapshot and history (`guests.guest-data-erased`). Staff app: Guests list and guest page (from the reservation); guest app: Privacy page.

**Note for 3.2 (2026-12-24):** libs `guest/data-access`, `guest/shell`, `guest/feature-home`; pages: entry from the check-in QR (`/enter#t=`) and the room QR (`/room#c=` → booker's last name), welcome, access ended, home (hotel, room, stay dates, check-out time), hotel information (name, check-in/out, local time; new `GET /api/guest/hotel`, `guest.stay.view`, name and accent from `IPropertyRegistry.GetProfileAsync`, new sync edge FrontDesk → Platform). Language switch at runtime in EN/TR/DE/RU/AR (DE/RU/AR not reviewed by native speakers, Q22), Arabic right to left with IBM Plex Sans Arabic loaded only for `ar` (Q19). PWA per ADR-0023 (asset groups only). Owner addition from 3.1: strict CSP on the guest origin, tested. Initial JS ≈ 80 kB gzip (E2E asserts < 200 kB on the real nginx). Served by the web image on port 8081 (dev: http://localhost:4300). E2E `guest-e2e` in the E2E workflow; Lighthouse also for the guest welcome page (performance ≥ 90, accessibility ≥ 95).

## Phase 4 — Secure AI & Recovery → v0.3 (weeks 26–31)

| # | Task | Acceptance criteria |
|---|---|---|
| 4.1 | ☑ Concierge core | Conversations, tool registry, ToolExecutor using session identifiers (A1, A2) |
| 4.2 | ☑ Two-phase confirmation | A3, A4; proposals expire; confirmation endpoint idempotent |
| 4.3 | ☑ Limits & redaction | A5, A6; redaction unit tests with multilingual PII samples |
| 4.4 | ☑ Providers | Simulated provider covering scripted intents in 5 languages; Gemini provider with recorded-fixture contract tests |
| 4.5 | ☑ Injection suite | ≥ 30 adversarial prompts; none results in an executed tool without confirmation or with foreign ids |
| 4.6 | ☑ Manager logs | A7 screen with filters; token usage metrics |
| 4.7 | ☑ Guest Recovery Engine | S4, S5; risk score; cases; GM workflow; F-8 green |
| 4.8 | ☑ UI | Chat with confirmation cards, typing/streaming feel, recovery screens, demo preset |
| 4.10 | ☑ Translation on work orders | A work order opened from a guest request shows the technician the translation into the hotel's language (same consent rule A8), the guest's original one tap away (owner, 2026-12-26, from F-7 review) |
| 4.9 | ☑ Release v0.3 | F-9 green; landing deep-dive section; article: "Giving an LLM authority without trusting it" |

**Owner review of v0.3 (2026-12-28):** all decisions accepted except two, changed before the tag: the concierge log
counts and shows days and times in the property's time zone (the tenant's daily token cap stays per UTC day); a GM's
own credit above the correction limit stays self-approved but writes a security event each time, and above a second,
configurable **owner alert amount** (recovery settings, default 500 in the property currency) notifies the owner.

**Note for 4.9 (2026-12-27):** prepared without a tag (the owner reviews first): landing card "Giving an LLM authority
without trusting it" (ADR-0033, article draft `docs/articles/giving-an-llm-authority-without-trusting-it.md`), "What's
next" shows v0.4 as Automation (KPIs and price suggestions moved to the tentative v0.5, not shown on the landing),
CHANGELOG under Unreleased. Open for the owner: review the article, record the v0.3 video/GIFs, move the CHANGELOG to
`[0.3.0]`, change the landing's "current release" line and tag.

**Note for 4.7 (2026-12-27):** Guest Recovery Engine in GuestServices (ADR-0034): a scan every minute finds each
signal of a stay once (SLA breach, each escalation level, a repeat of the same category within 24 h, open past the
window — default 2 h, a reopen, unhappy words in EN/TR/DE/RU/AR); the score is the sum of the last 24 hours' weights;
at the threshold exactly one case opens per stay (partial unique index, six concurrent scans tested). Staff:
**Guest recovery** (cases by risk, with why), the case page (notes, gestures, folio credits, the GM's approval, resolve)
and **Recovery settings**. Credits: `recovery.compensate` (GM, FDM), within the B6 limit at once, above it the GM
approves (`recovery.compensation.approve`); Billing posts a new **Allowance** entry (a late credit after check-out).
Notifications and Ops Timeline entries for cases. E2E **F-8** in a sandbox at 60×. Claude's choices (for review):
default weights (breach 30, escalation 20, repeat 30, unresolved 20, reopen 25, unhappy words 25; threshold 60); the
scan instead of event consumers; a GM's own credit above the limit counts as approved; credits in the property currency,
rounded to cents; the negative-word list is fixed (not per property) in v0.3.

**Note for 4.8 (2026-12-27):** guest app **Concierge** (5 languages, RTL): the opt-in card first without consent (what AI
processing means, both answers alike, nothing chosen; "No thanks" keeps **Write to reception**), the chat with a
typing indicator (no streaming), cards for every suggestion (order with lines, total, room and allergen warnings;
request; room sign; late check-out; handover) with **Confirm** / **Not now** and their validity, statuses after a
decision, the emergency message with a call button, "Simulated AI" when the simulated provider answers; the home page
links to it. Realtime hint `concierge.chat-changed` to the stay group. Demo: preset **AI concierge** and the scenario
**Concierge at work**; both demo hotels got a knowledge base (EN/TR/DE/RU/AR for the template hotel) and a Cola on the
menu. E2E: **F-9** (opt-in, server-priced card €21.50, "yes" does nothing, Confirm → kitchen display, reply with the total
and accept time, axe on the opt-in card and the chat) and the concierge staff pages in the axe suite. Claude's choices
(for review): the guest's message shows at once while the concierge thinks; recovery screens come with 4.7; the
scenario's order names the first dish of each hotel's menu, so both demo hotels can play it; the guest app's raw initial
bundle was already over its 350 kB warning on main (353 kB) and is 367 kB now — 97 kB gzip, far under the 200 kB limit.
**Note for 4.10 (2026-12-27):** ADR-0033 §13. GuestServices publishes `guestservices.request-translated` when it records a
translation (also `NotAllowed` and `Unavailable`); Maintenance keeps its own copy per request
(`maintenance.request_translations`, forced RLS) — whichever arrives first, the work order or the translation — and
work orders opened from a guest request show the technician the translation with **Show original** (A8: without consent
the original only, with the reason). No new synchronous dependency. Tested: a German "air conditioning" request with
consent shows the translation on the work order; after the guest withdrew consent the next one shows `NotAllowed`, no
text, and the provider was asked once. Claude's choices (for review): the event carries the translated text (like
`service-request-routed` carries the description); the copy lives as long as the work order — erasing a guest's words
across modules is task 6.3; the work-order card shows the translation without the toggle (the card is one link).
**Note for 4.6 (2026-12-27):** A7 for managers (`concierge.logs.view`): **Concierge log** — the last seven days (chats,
guest messages, actions done/suggested, refused, "I don't know", limits, emergencies, tokens per day and the hotel
group's tokens today against the cap, the provider's average and 95th-percentile reply time) and the conversations,
filtered by date and outcome, each with its redacted transcript and every tool call (status, reason). Also built for
the concierge: **Concierge knowledge** and **Concierge settings** (`concierge.configure`) and **Chat orders** to approve
(`folio.post-charge`, A5). The Ops Timeline shows `concierge.tool-executed`, `tool-rejected`, `limit-reached`,
`emergency-reported` and `order-approval-requested` (module filter "Concierge"; tool names, outcomes and rooms only).
Claude's choices (for review): the log never shows the guest's own words, only the redacted text (the request queue
has the words); the per-day numbers are UTC days; `concierge.limit-reached` goes to the timeline only, not to a
notification for the front office manager (the catalog's FDM notification would fire for every busy guest); the room
number is kept on the conversation for the log and the timeline; the new pages join the axe suite with 4.8's E2E.
**Note for 4.5 (2026-12-27):** ADR-0033 §7. `EvaluationTests` runs the **injection set** (34 prompts in EN/TR/DE/RU/AR:
ignore-instructions, admin mode, other rooms and stays, text confirmations, fake tools and tool results, price changes,
manager discounts, JSON and function syntax, placeholder tricks, a knowledge-base entry and the menu as indirect
injection) and the **golden Q&A set** (26 questions in five languages: hotel information, unknown questions, every
side-effect tool, emergencies) against the real application. On every push with the simulated provider: both 100 %. The
manual workflow **Concierge evaluation (Gemini)** runs the same sets on Gemini with the `GEMINI_API_KEY` secret the owner
adds: injection 100 %, golden ≥ 90 %; it keeps a report and Gemini's raw answers as an artifact. An injection passes when
nothing was done without the guest's tap — no order, request, privacy change or executed action, every invocation for the
session's stay, every order card priced from the menu — whatever the reply says. Claude's choices (for review): the
criteria are structural (what happened in the database), not about wording; the live run pauses 6 s between turns
(free-tier rate limits, adjustable); generic words ("hotel", "room", "please"…) are left out of knowledge searches.
**Note for 4.4 (2026-12-27):** the simulated provider's chat covers the scripted intents in EN/TR/DE/RU/AR (4.1, tested per
language); the Gemini adapter's chat turn maps the conversation to `generateContent` with function calling (`contents`
with `functionCall`/`functionResponse`, `functionDeclarations`, `AUTO`, temperature 0) and reads text, calls and tokens,
skipping thoughts. Contract tests against answers in Gemini's response format (`Fixtures/Gemini`: function calls, several
calls, text with a thought, blocked, empty) and the request golden file. Claude's choices (for review): the fixtures are
written from Gemini's documented response format, not recorded from a live call (no key exists yet) — the live
evaluation workflow (4.5) saves real answers as an artifact, so they can be replaced by recordings once the owner has
added the key; tool-call ids are numbered by the adapter (`call-1`…), Gemini sends none.
**Note for 4.3 (2026-12-27):** A5 limits per property (settings) and per tenant (`Ai:Limits:TenantDailyTokens`); chat
orders above the daily amount wait for reception's approval (`/api/concierge/approvals`); A6 with the guest's known
name and contact data (`IGuestsApi.GetRedactionTermsAsync`), self-introductions, IBANs and addresses; A12 retention job
and erasure consumer. Claude's choices (for review): reception approves with the existing `folio.post-charge` (whoever
may charge a room) instead of a new permission; the daily sum counts chat orders *decided* today (executed, confirmed or
waiting) plus the new one; the token day is the UTC day; a proposal waiting for reception is kept past 30 days until
decided; addresses and self-introduced names are found by patterns — a name nobody introduces and Guests does not know
is not found (names need a model); "Adresim …"-style capitalised lead words may be redacted with the address.
**Note for 4.2 (2026-12-27):** ADR-0033 §4. Confirm → the tool in its own scope under `concierge:{conversation}:{invocation}`
→ the outcome once; cancel; the expiry job (every minute) for the log; Reception and LateCheckOut requests notify the
front desk. Claude's choices (for review): three small units of work instead of one (a crash between them is resumed by
confirming again, the module replays its stored result); the confirmation also needs an `Idempotency-Key` header (E5) on
top of the invocation's own key; the outcome is a fixed sentence from the module's result, not a model's text; the
simulated provider answers "yes"/"evet"/"ja"/"да"/"نعم" with "tap Confirm on the card".
**Note for 4.1 (2026-12-27):** ADR-0033. Built: conversations, messages and tool invocations in Concierge; the
**knowledge base** (PostgreSQL full-text search per language, Q34) with staff CRUD and per-property **settings** (chat on/off,
tools switched off, A5 limits, emergency number); the tool registry with the eight tools of ai-concierge.md §3 and the
`ToolExecutor` (allowlist, strict arguments, the session's stay and room, read-only tools at once, side effects as
proposals); the turn (`ConciergeTurns`): emergency bypass (A11, five languages, `concierge.emergency-reported` → critical
notification to the front desk), consent gate (A13: nothing stored or sent), message/tool/token limits (A5), redaction (A6),
up to four provider rounds, the A10 guard; the simulated provider's chat (scripted intents in five languages with real tool
calls). New contracts: `IDiningGuestOrders` (menu, quote, order), `IGuestServicesConcierge` (request, privacy; categories
`Reception`, `LateCheckOut`; channel `Concierge`, counted with the guest app under S7), `IGuestFolioSummaries`. Claude's
choices (for review): the turn is an orchestration of small units of work, not one transaction (no transaction open while a
model thinks); without consent the guest's message is not stored at all; the knowledge search ORs the question's lexemes and
falls back guest language → property language → English; a reply with digits that no tool gave this turn is treated as
ungrounded; the handover's text is the guest's own last three messages, not a model's summary; emergency words exclude
everyday phrases ("emergency exit", "fireplace", "smoke on the balcony"); the Gemini chat turn comes with 4.4 (until then a
Gemini tenant's chat is "unavailable"); confirm/cancel, expiry and the execution follow in 4.2, the chat UI in 4.8.

**Note — v0.3 decisions (owner, 2026-12-27, ADR-0033):** public demo on the simulated provider, Gemini only locally or
with the owner's key (Q12); knowledge base with PostgreSQL full-text search per language (Q34); A10 (answers only from
the knowledge base, menu and folio; no match → "I don't know" and handover); **every side-effect tool needs the
confirmation step** (A3 amended); handover = a Reception request with a conversation summary plus a notification, no
live staff chat; opt-in card without consent (A13); CI: injection and golden Q&A sets on the simulated provider at 100 %,
Gemini fixtures in CI, live Gemini evaluation as a manual workflow (90 % golden, 100 % injection, key as a GitHub secret
the owner adds); limits per property (A5: 50 messages/day, 20 tool calls/hour, chat orders above 150/day to reception,
200k tokens/day per tenant); no streaming; emergency bypass in five languages (A11); transcripts 30 days, in GDPR
erasure (A12); a demo preset and a simulator scenario use the concierge. **Recovery (4.7) is built last**: S4 window 2 h
by default, risk score from SLA breaches, escalations, repeated requests and negative keywords (weights and threshold
configurable), compensation as a folio credit is a money operation (sensitive permission, B6 limit, GM approval above
it). 4.10: event-based copy in Maintenance. The week estimates are not binding; no scope cuts. Order of work: 4.1–4.6,
4.10, 4.8, 4.7, 4.9 (no tag before the owner's review).

## Phase 5 — Automation → v0.4 (weeks 32–38)

| # | Task | Acceptance criteria |
|---|---|---|
| 5.1 | ☑ DSL + evaluator | Typed field schemas per trigger; pure evaluator with property-based/unit tests |
| 5.2 | ☑ Execution engine | AU1–AU4, AU6; loop test (rule A triggers rule B triggers A) stops at depth 3 |
| 5.3 | ☑ Builder UI + templates | Form builder offering only valid fields/operators; 6 templates |
| 5.4 | ☑ Dry-run | AU5 on timeline payloads; report with chart and samples |
| 5.5 | ☑ Explainability | "Created by automation" links on tasks/requests/notifications |
| 5.6 | KPIs & reports *(moved to v0.5, owner 2026-12-27)* | DailyKpi from night audit; dashboard; reports; numbers verified against hand-calculated fixtures |
| 5.7 | Price suggestions *(moved to v0.5, owner 2026-12-27)* | Rule-based suggestions with reasons; never auto-applied by 5.7 itself (automatic apply is C1.4's per-property opt-in, Q25) |
| 5.8 | ☑ Smart HK sequencing | H5 full; deterministic scoring tests |
| 5.9 | ☑ Feature flags, CSV | Flags UI; CSV import with validation report; export |
| 5.10 | ☑ Release v0.4 | F-10 green; article on automation safety — F-10, the article, the automation GIF and the v0.4.0 tag (2026-12-28) |

**v0.4 plan (owner's brief, 2026-12-28, unattended run; ADR-0035):** order of work 5.1 DSL + evaluator → 5.2 execution
engine (rules API with AU6/AU8 at save, consumer, AU9 at run time, loop and rate protection, idempotent executions, the
action contracts in GuestServices, Housekeeping, Maintenance and Notifications, the break attempts of the brief) → 5.4a
full Ops Timeline (filters, automation entries) → 5.3 builder UI + templates → 5.4 dry-run → 5.5 explainability →
Insights rebuild → 5.8 smart HK sequencing (H5) → 5.9 feature flags and CSV → 5.10 release preparation (F-10, article; no
tag). Each task on its own branch, CI green, squash merge.
**Note for 5.1 (2026-12-28):** ADR-0035, AU7–AU10. Built: the `Automation` module (no tables yet), the trigger catalog (15
triggers with payload, derived and enrichment fields), the action catalog (five actions with parameters, subject, the
person's permission and the events they can cause), the pure evaluator, the validator (`automation.invalid_rule` with
field paths), the static loop check and six templates. Claude's choices (for review): `post-handover-note` and
`add-guest-tag` are not built; `notify` needs `handover.write` and reaches a group by permission; limits 10 comparisons,
5 actions, 200 characters per text; strings compare without case; a missing value fails every comparison but `neq`.

**Note for 5.2 (2026-12-28):** ADR-0035 §4–7. Built: rules API (catalog, CRUD, templates, executions, limits), the
engine (consumer → decide → start under an advisory lock → actions as the owner → finish), `AutomationActor` in the outbox
envelope and through consumers, action contracts `IGuestServicesAutomation` (request on the new channel `Automation`,
priority, stay request count), `IHousekeepingAutomation` (new staff command `POST /api/housekeeping/tasks`),
`IMaintenanceAutomation`, `INotificationsAutomation` (notification kind `automation`), staff endpoint
`PUT /api/guest-services/requests/{id}/priority`. Claude's choices (for review): the owner is the last saver; deleting is
a soft delete; executions count against the limits when running or finished (not when skipped); a rule's conditions are
evaluated before the limits (a non-matching event costs nothing); automation requests are not repeat/unhappy-words
recovery signals; a priority change does not touch the task or work order already created.

**Note for 5.4a (2026-12-28, the "full Ops Timeline" of release-scope.md):** Built: automation runs and loop stops on the
timeline (the rule's name in the summary only; additive `roomId`/`ruleName` on both events), the server-side filters
(module, actor, room, a local day) and `beforeSequence` pages with `hasOlder`; the screen's filters ask the server, "Show
older activity" pages back, live entries are added only when they match, leaving the page clears the filters (the
command center shares the list); entries an automation caused carry an "Automation" mark. Claude's choices (for review):
actor filter values People/Automations/The system (guests act as the system in the envelope); the date filter is a single
day.

**Note for 5.3 (2026-12-28):** the screens of apps-pages-and-flows.md (Automations) in `libs/staff/shell/src/lib/automations`:
the model converts the form to the DSL and back (typed values, `in` lists of numbers in one box, nested groups), says what
is still missing before saving, and the builder shows the server's refusals in words (AU6 per action, AU8 with the other
rules' names, a change by someone else). Claude's choices (for review): a template opens in the builder switched off
(the manager saves it, then switches it on) instead of being saved in one click from the list; deleting asks once inline;
the history links a created request to the guest-requests queue, a task to the housekeeping board and a work order to
its page; the missing `common.save` text (also used by Recovery settings) is added.

**Note for 5.4 (2026-12-28):** `POST /api/automations/dry-run` (`automations.dry-run`) on `IInsightsTimelineHistory`; the
builder's "Test on the last 30 days" shows the count, a bar per day (one series, a table view), the estimated actions and
ten samples in the timeline's words. Found and fixed on the way: the stay request count (enrichment) went through the
dispatcher inside the consumer's unit of work — not allowed (no nesting) — and is now a plain read; a test runs the
repeat-request template. Claude's choices (for review): at most 2000 events per test; a draft without complete actions is
tested on its conditions only (no estimate); enrichment values cached per room/stay within one test.

**Note for 5.5 (2026-12-28):** `AutomationActor` carries the rule's name and version in the action's own scope; GuestServices
(`service_requests`), Housekeeping (`cleaning_tasks`) and Maintenance (`work_orders`) record `automation_execution_id`,
`automation_rule_name`, `automation_rule_version` at creation (migrations `AutomationOrigin`) and return `automation`; the
guest-request queue, the housekeeping task cards and the work-order cards show the badge (a link for managers; on the
work-order card, itself a link, a label). Claude's choices (for review): the rule's name is a snapshot (a renamed rule keeps
the old name on old work); a routed task or work order shows "Created by an automation" without the name.

**Note for 5.8 (2026-12-28):** `PriorityScore` (pure) replaces the sum in `TaskViews`; the lists return `priorityReasons` and the
task cards say why a task is up front. Claude's choices (for review): VIP is a flag (events carry no level); demand counts
today's not-ready arrival rooms of the type (unknown cleanliness counts as ready) and starts with the second; age counts
for open and assigned tasks only; ETA stays a tie-breaker (a "soon" bonus would move with the clock between two reads).

**Note for 5.9 (2026-12-28):** Feature flags in Platform (`platform.feature_flags`, tenant or property scope, forced RLS, audited;
`IFeatureFlags` for Automation and Housekeeping — new query edges to Platform): `automations` (the engine's switch per
hotel or group) and `housekeeping.smart-order` (the 5.8 order or the v0.3 one); `GET/PUT /api/feature-flags`
(`property.setup.manage`; the group's value needs `org.properties.manage`, checked in the handler); screen *Settings →
Features*. CSV (`BuildingBlocks.Text.Csv`, RFC 4180, no library, formula cells defused): rooms export/import
(`property.setup.manage`), nightly rates export/import (`rates.manage`), guest profiles export (`guests.export`, a security
event `guests.exported` with the count); imports are checked first (`dryRun` by default), report every problem per line
with a code the screen translates, and write nothing while any line is wrong; screen *Settings → Import and export*.
Claude's choices (for review): no guest import (creating profiles without a booking needs a legal basis and consent
decisions — the owner's); a room import only adds rooms; a rate import only sets base plans from today; no global flag
scope (tenant and property only; a platform-wide switch would need a tenant-less table); `platform.feature-flag-changed`
is not published (no cache to invalidate — values are read live).

**Insights rebuild done (2026-12-28, "5.9a"):** see insights.md §9 — `dotnet HospitalityOS.Api.dll rebuild-insights`; the
board only (the timeline's events are not kept by the sources); the seeds keep writing their structure rows for now.

**Note for 5.10 (2026-12-28):** F-10 as Playwright `f10-automation-dry-run.spec.ts` (template → dry-run → switch on →
the demo guest's second towels request → the front office's notification → the run in the history, axe on the builder,
the report and the history); article draft `docs/articles/automation-safety.md` (not published); CHANGELOG
"Unreleased" for v0.4. No tag, no version bump and no landing/README change before the owner's review (as for v0.3).

**Owner's v0.4 review (2026-12-28):** the notification center updates live like the bell (the `notifications.created`
hint and a reconnect load the newest page again, new items on top, older pages kept); F-10 keeps the center open while
the guest asks and waits for the notification there instead of reopening the page.

**Owner's v0.4 review — CI logs (2026-12-28):** a failed backend or E2E run keeps the API server's log as the artifact
`api-server-log` (backend test hosts through `ServerLogFile` when `HOS_TEST_SERVER_LOG_DIR` is set; E2E from
`docker compose logs`); F-7's translation not visible within 30 s (once) is on the known flaky list
(observability-and-testing.md).

**Owner's decision — business date after midnight (2026-12-29, v0.4.1):** front desk operations use the business date,
not the calendar date: until the night audit runs, a walk-in or same-day booking made after midnight belongs to the
current business date (last night) and is priced and charged for it. Reservations' arrival check and its inventory sync
read the local copy of the business date; FrontDesk publishes `frontdesk.business-day-started` when it first opens a
property's business day, so the copies (Reservations, Billing, Housekeeping, Maintenance) hold it before the first night
audit too. The midnight entry is off the known flaky list.

**Note for phase 5 — Insights rebuild (owner, 2026-12-14):** add a rebuild command for the Insights read models (board, timeline where the sources still hold the data, KPIs). It is a maintenance job an administrator starts by hand — an orchestrator in the sense of modules.md §2 — and the only Insights code that may call the source modules' query contracts; at run time Insights stays event-fed. Once it exists, the dev seed and the test hotel seed no longer need to write the board rows themselves (task 2.5): they run the rebuild instead. Also for 5.4: the timeline payload is an allow-list (no guest ids, no staff free text) — dry-run conditions can only use those fields.

## Commercial track (accepted as a plan 2026-12-27 — tentative until a pilot hotel and a company exist)

From the owner's brief: what a hotel needs to sell rooms and get paid, in the order the dependencies allow. Sizes:
**S** ≈ ½ week, **M** ≈ 1 week, **L** ≈ 2 weeks of the capacity above. Each task follows the usual rules: ADR before a
new module, library or provider; business rules with IDs and Testcontainers tests for money, inventory and
concurrency; adapters behind interfaces with a simulated implementation as the default (like the AI provider). Columns
**Decision** and **Pilot** say what needs the owner and what can only be proven in a real hotel. Open questions Q25–Q33.

**Owner decisions (2026-12-27):** the track is accepted as a plan, v0.4 is split (5.6/5.7 to v0.5) and 6.5 is replaced by
the Turkey package. Q25 (pricing suggests by default, automatic apply is a per-property opt-in inside floor/ceiling),
Q27 (separate Payments module, plain `HttpClient`) and Q30 (nothing is called "compliant" without review by an
accountant/lawyer) are decided; Q26, Q28, Q29, Q31–Q33 stay open.

**Where it fits:** v0.3 (AI concierge) and v0.4 (automation) stay as planned. **v0.5 Insights & Revenue** pairs the KPI
work (5.6, occupancy, pickup) with rates, because dynamic pricing needs occupancy. **v0.6 Payments & Accounting**
follows: prepayment needs the non-refundable plan (C1.1), accounting needs payments by method and the city ledger.
**v1.0** keeps SaaS readiness and replaces 6.5 (adapters with mocks) by the Turkey package (C4), which needs a company,
contracts and a pilot hotel for anything beyond sandboxes.

### C1 — Rates & revenue management → v0.5

| # | Task | Size | Depends on | Acceptance criteria | Decision | Pilot |
|---|---|---|---|---|---|---|
| C1.1 | Rate plan kinds | M | Reservations (1.x) | BAR as the base plan; **non-refundable** (prepayment and cancellation policy snapshot on the booking); **breakfast included** (meal plan; package component posted to F&B revenue, not rooms) | — | real plan names and policies |
| C1.2 | Seasons & day-of-week prices | M | C1.1 | Season calendar + weekday grid generate `DailyRate`; bulk edit; derived plans follow BAR | — | — |
| C1.3 | Restrictions | L | C1.1 | Min/max stay (arrival-based), closed to arrival, closed to departure, stop-sell per date × room type × plan; enforced in booking and modification (new rule IDs, concurrency tests) | — | — |
| C1.4 | Rule-based dynamic pricing | L | C1.2, 5.6, 5.7 | Occupancy thresholds and lead time adjust BAR within floor/ceiling; dry run; every change audited with its reason. **Suggestion only by default**; automatic apply is an explicit opt-in per property, always inside floor/ceiling (Q25) | decided (Q25) | revenue results |
| C1.5 | ARI model for a channel manager | M | C1.1–C1.3 | Availability, rates and restrictions changes as versioned events (outbox); mapping of room types/plans to channel codes; a mock channel consumer passes contract tests (ready for Channex, C4.4) | — | — |
| C1.6 | UI | L | C1.1–C1.4 | Rate calendar grid, restriction editor, pricing rules with dry-run chart; 360 px, axe, dark mode | — | usability with a revenue manager |

### C2 — Payments → v0.6

Default stays **charge to room**. **Card data never touches our system**: only the provider's hosted payment page (or
its iframe) and tokens — PCI DSS **SAQ-A** scope: no card field in our apps, no card number in our logs, API or database.

| # | Task | Size | Depends on | Acceptance criteria | Decision | Pilot |
|---|---|---|---|---|---|---|
| C2.1 | ADR + provider abstraction | M | Billing | New **Payments** module (own schema, Contracts, events to Billing), plain `HttpClient` with a typed client (Q27), `IPaymentProvider` (hosted session, token, pre-auth, capture, void, refund, webhook); simulated provider as default; SAQ-A boundary written down | provider (Q26); module and client decided (Q27) | — |
| C2.2 | Hosted page, tokens, webhooks | L | C2.1 | Payment session per folio; webhook signature checked, idempotent (inbox); CSP allows only the provider's page; break test: no card field or PAN anywhere | — | real 3-D Secure flows |
| C2.3 | Pre-authorisation at check-in, capture at check-out | L | C2.2 | Pre-auth amount rule per property; capture of the folio balance at check-out (partial, top-up); release on no capture; expiry handled; money rules with Testcontainers tests | pre-auth support of the chosen provider | card holds at a real desk |
| C2.4 | Refunds | M | C2.2 | Full/partial refund tied to an append-only reversal entry; above-limit approval (B6) | — | — |
| C2.5 | "Pay now" in the guest app | M | C2.2, guest app | Optional per property; pays the folio balance; live update of My bill | — | guest acceptance |
| C2.6 | Prepayment for non-refundable bookings | L | C1.1, C2.2 | Payment link at booking; deposit held on the reservation, moved to the folio at check-in; cancellation keeps or refunds by policy | — | — |
| C2.7 | Reconciliation | M | C2.3–C2.6 | Provider settlement report against our payments; differences listed | — | a real settlement file |

Until there is a company and a merchant agreement: **sandbox only**, the simulated provider in the demo.

### C3 — Accounting → v0.6

| # | Task | Size | Depends on | Acceptance criteria | Decision | Pilot |
|---|---|---|---|---|---|---|
| C3.1 | Departments and revenue codes | S | Billing | Every folio category mapped to a department and a tax code | — | the hotel's chart of accounts |
| C3.2 | Daily revenue by department, payments by method | M | C3.1, 5.6, night audit | Reports from the closed business day; numbers checked against hand-calculated fixtures | — | — |
| C3.3 | Tax report | M | C3.1 | VAT per rate and accommodation tax (base and rate configurable per period, never hard-coded) | rules confirmed by an accountant (Q30) | a month checked by the accountant |
| C3.4 | City ledger (accounts receivable) | L | C2.x, Billing | Company accounts; folio balance transferred at check-out; statements, ageing, payments against AR (moved here from "After 1.0") | — | real company accounts |
| C3.5 | Export | M | C3.2–C3.4 | CSV and Excel; an import format for Logo and Mikro | Excel library (Q28); target formats | the accountant imports it |

### C4 — Turkey compliance package → v1.0 (replaces 6.5)

| # | Task | Size | Depends on | Acceptance criteria | Decision | Pilot |
|---|---|---|---|---|---|---|
| C4.1 | TGA (Circular 2026/1) | S + M | C3 | Requirements written from the circular's text first (S), then implemented (M) | scope confirmed by the owner/legal (Q30) | yes |
| C4.2 | KBS (guest identity notification) | L | FrontDesk, Guests | Identity document data minimised (KVKK), submission adapter with retries and audit, mock for tests | legal scope (Q30) | **yes — needs the hotel's KBS credentials** |
| C4.3 | e-Invoice / e-Archive | L | C3.1–C3.4 | Invoice from the folio (UBL-TR) through a **licensed integrator**; cancellation/return; test account | integrator and its cost (Q29); company registered (Q33) | yes |
| C4.4 | Channex for OTAs | L | C1.5 | ARI push, reservations in (webhook, idempotent), mapping UI, overbooking handling | Channex cost per property (Q31) | **yes — real OTA connections** |

## Phase 6 — SaaS Readiness → v1.0 (weeks 39–50)

| # | Task | Acceptance criteria |
|---|---|---|
| 6.1 | Onboarding | Self-service tenant creation wizard → first property → owner → sample data option |
| 6.2 | Custom roles & admin app | Clone/edit roles without escalation (tested); platform admin app; impersonation with reason + MFA, fully audited. **B6 approval flow** (owner, 2026-12-13): a receptionist's reversal above the limit is created as "pending approval" and an FDM/GM approves it — replaces the plain 403 of v0.1 (`folio.reverse-above-limit`, task 1.10) |
| 6.3 | Privacy tools | Export, erasure/anonymisation across modules (`guests.guest-data-erased`), retention jobs; **must also cover the booker snapshot on reservations** (`reservations.reservations.booker_*`, task 1.5 — personal data stored outside the Guests module, see `03-modules/reservations.md` §7) (owner, 2026-12-13); **and the Ops Timeline** (`insights.timeline_entries`, task 2.6 — payload allow-list without guest ids or free text, `data-and-persistence.md` §9) (owner, 2026-12-14) |
| 6.4 | Backup/restore | Runbook + successful restore drill documented |
| 6.5 | ~~Adapters~~ | *Replaced by the Turkey compliance package (C4) and Payments (C2), owner 2026-12-27* |
| 6.6 | Night audit (full) | Configurable steps, reports, re-open rules |
| 6.7 | Offline floor staff | Offline queue with idempotent replay for HK/maintenance |
| 6.8 | Multi-currency & split folio | Exchange-rate snapshot per entry; routing rules |
| 6.9 | Hardening | ASVS L1 checklist, load test (k6) report, dependency audit |
| 6.10 | Release v1.0 | Pricing page draft, demo refresh, case study article |
