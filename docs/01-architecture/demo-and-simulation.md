# Demo Experience and Simulation

The demo is a product feature, not an afterthought: it is what a reviewer sees first. Decisions: ADR-0006 (sandbox as tenant), ADR-0007 (demo auth via real JWTs).

## 1. Visitor journey (target: populated demo in ≤ 2 clicks, ≤ 5 s)

1. Landing page → **"Open live demo"**.
2. Backend creates a sandbox tenant cloned from the template hotel (< 2 s, checked nightly by the Performance budgets workflow) and returns a demo session.
3. Demo shell opens with the **role switcher** and the **multi-panel view** preset "Check-out → housekeeping" (front desk + housekeeper phone + live room board side by side). From v0.2 the default preset becomes "Guest orders room service" (guest phone + kitchen display + front desk).
4. A guided tour (5–7 steps, skippable) suggests actions: check out a room and watch housekeeping react, mark a room out of order and see the conflict at the front desk, switch roles to see permissions change (v0.2+: place an order as guest, accept it in the kitchen, see the folio update).
5. Banner shows sandbox expiry ("This hotel resets in 2 h 51 min") and a "Reset now" button.

## 2. Sandbox tenants (ADR-0006)

| Aspect | Design |
|---|---|
| Creation | `POST /api/demo/sandboxes` (anonymous, rate-limited per IP, CAPTCHA-free); answers the sandbox id, the demo token (once), the expiry and both hotels with their accent colours (task 2.9) |
| Mechanism | Clone the **frozen** template tenants (ADR-0018) with set-based SQL — catalog-driven, staged in the source tenant's RLS context and written in the target's (as `hos_app`), ids remapped by a random per-clone uuid prefix, one transaction per tenant, both hotels in parallel, from the template rows staged when it was frozen. Measured 0.8–1.0 s |
| Dates | Every date and instant (also ISO dates inside text and JSON) moves by *today − template day*: each sandbox shows the seed day's exact picture (design-tokens.md §6) on today's dates |
| Flags | `Tenant.IsDemo = true`, `DemoExpiresAt = now + 3 h` |
| Limits | Max 50 active sandboxes globally (oldest idle evicted), 3 per IP per hour |
| AI | `SimulatedAiProvider` forced |
| Email | Captured (Mailpit) or disabled; never sent externally |
| Cleanup | `DemoSandboxCleanupService` every 5 min: the registry (`hos_platform`) lists expired sandboxes, `platform.delete_demo_tenant` (definer, refuses non-demo tenants and templates) deletes each tenant and its users |
| Second hotel | Each sandbox also gets a sibling demo tenant "Harbor City Hotel" (own template: 24 rooms, London, GBP, a week of history, its own accent colour) for the isolation playground |

## 3. Demo authentication (ADR-0007)

- The demo session holds a **demo session token** bound to the sandbox tenant.
- `POST /api/demo/sandboxes/{id}/switch-role { role: "Receptionist" }` returns a **real staff JWT** for the seeded demo user with that role in that sandbox (and a guest access token for the guest role).
- The endpoint is registered only when `Demo:Enabled = true` and refuses any tenant with `IsDemo = false` (T6). A test asserts both.
- **Hosted demo:** the API runs in the environment `Demo` (`deploy/compose.demo.yml` on top of the production file), whose `appsettings.Demo.json` turns the demo on with the ADR-0006 limits; start-up fails in Demo without them and in Production with any demo feature. The staff app shows a permanent notice there (sample data, resets, no real personal data), from `GET /api/deployment`.
- Result: reviewers exercise the **real** authentication and permission system; switching to Housekeeper genuinely hides folio data.
- **Current state (task 2.10):** `POST /api/demo/sandboxes/{id}/switch-role` (Identity) with the demo token in the
  `X-Demo-Token` header and `{ role: Receptionist|FrontOfficeManager|Housekeeper|Technician|Manager, hotel: Hotel|Sibling }`. Platform
  (`IDemoSandboxAccess`) checks the token (SHA-256, constant time), the expiry and that both tenants are demo tenants;
  Identity then signs in as the seeded user with that role (REC, HK, TEC, GM) through the normal session path —
  a session row and an access token, **no refresh token**: several roles are open at once in one browser and the
  refresh cookie is shared by all its windows, so a panel renews by switching again. Unknown sandbox, wrong token and
  expiry all answer 404 (`demo.sandbox_not_found`), checked before the body. `GET /api/demo/sandboxes/{id}` (expiry
  and hotels) and `DELETE /api/demo/sandboxes/{id}` (reset) take the same header. Guests (v0.2) are not in the role bar yet.

## 4. Multi-panel view

- Demo shell renders up to 3 panels; each panel is an `<iframe>` of the staff or guest app with its own token (same origin, separate storage partition via a `panelId` query param that namespaces local state).
- Presets: "Check-out → housekeeping" and "Out-of-order conflict" (v0.1), "Room service flow" and "Guest request with SLA" (v0.2), "AI concierge order" (v0.3).
- Panels are responsive: on mobile, the shell shows one panel with a tab bar.
- **Current state (task 2.10):** `/demo` in the staff app (`libs/staff/feature-demo`): start page (also linked from
  the sign-in page), then the shell — role bar (one role alone), presets "Check-out → Housekeeping" (receptionist front
  desk, housekeeper phone at 400 px, manager room board) and "Out-of-order conflict" (manager blocks a room, receptionist
  sees the conflict, technician's work orders), expiry banner ("resets in 2 h 51 min") with "Reset now" (confirm),
  a 6-step skippable tour (non-modal, remembered in the browser). A panel is the staff app in an iframe opened with
  `?demoPanel=<Role>:Hotel`; on its first load the app moves that into `window.name`, which survives navigation inside
  the frame, and its `AuthStore` takes its session from the role switch instead of the refresh cookie. The sandbox (id,
  token, expiry, hotels) is kept in `localStorage`. nginx allows same-origin framing only (`X-Frame-Options: SAMEORIGIN`,
  `frame-ancestors 'self'`).
- **Task 3.13:** the role switch also accepts `MaintenanceSupervisor` (the sandbox's maintenance supervisor, whom a
  maintenance request's first escalation tells) for the F-7 E2E; it is not on the role bar.
- **Current state (task 3.12):** the role bar has the v0.2 roles (housekeeping supervisor, kitchen, runner, F&B manager)
  and **Guest**: the guest is not a panel — the guest app keeps `frame-ancestors 'none'` — but a card with the check-in QR
  of the demo guest's stay (the first in-house stay by room number, then pinned by id in `platform.demo_guest_stays` while it is in house, across restarts; the simulator never touches it) and a link that opens the guest app in
  a new tab (`POST /api/demo/sandboxes/{id}/guest-access`, demo token). Presets "Guest requests" (request queue, housekeeper
  phone, Ops Timeline), "Room service" (kitchen display, runner phone, F&B report) and "Shift handover" (reception
  prepares, front office manager approves, manager's notifications); each preset offers the simulator scenario that shows
  it at work.

## 5. Tenant Isolation Playground

A page that:
1. Shows Aurora and Harbor side by side (counts of rooms, reservations, guests).
2. Lets the visitor try to fetch a Harbor reservation while authenticated as Aurora's receptionist → shows the 404 and the (sanitised) request/response.
3. Shows a "raw SQL without tenant context" demo result from a read-only diagnostic endpoint (demo-only): 0 rows — RLS explained in 3 lines with a link to the ADR.
4. Shows the latest CI run of the tenant isolation test suite (badge + count of endpoints tested).

**Current state (task 2.11):** `/demo/isolation` (`IsolationPlaygroundPage`). Both hotels as their receptionists (two
role switches): rooms, reservations ±30 days, guests in house, each card edged in its hotel's accent (contrast-checked
per theme). "Fetch a Harbor City Hotel reservation" calls `GET /api/reservations/{id}` with Aurora's token → 404, shown
as request (token masked) and answer (trace id removed), and the same call as Harbor's receptionist → 200. "Run the
query": `GET /api/demo/sandboxes/{id}/diagnostics/rls` (demo-only, `X-Demo-Token`, T6) — `hos_app`, `READ ONLY`, counts
every tenant table from the catalog without `app.tenant_id` (0 rows) and with the visitor's hotel; the page shows the
SQL for `reservations.reservations`, the totals and a 3-sentence RLS explanation linking ADR-0002. CI numbers:
`frontend/apps/staff/public/tenant-isolation.json`, written by `EndpointIsolationTests` with
`HOS_UPDATE_ISOLATION_REPORT=1` and compared on every run (stale → CI fails); the README badge reads the same file.

## 6a. Demo template seed (since 2026-12-14, ahead of 2.9)

The template hotel's operational data is created by the API itself in a **separate process mode** (`dotnet HospitalityOS.Api.dll seed-demo`, the compose service `seed`):

| Aspect | Design |
|---|---|
| Guard | Only in the `Development` environment; in any other environment (or with an unknown `Host:Mode`) the process **does not start** (tests `SeedDemoModeGuardTests`). Never a mode of a serving API: the server listens on `127.0.0.1:0` and exits when done; the compose API waits for it (`service_completed_successfully`) |
| Clock | `VirtualClock` (real time + offset, never backwards) replaces `IClock`; JWT lifetimes are validated against it (simulated staff sign in again when their 15-minute token has run out in virtual time) |
| Execution | `HotelOperations` calls the real HTTP endpoints as seeded staff (reception, front office manager, housekeeper, HK supervisor, maintenance supervisor): permissions, validation, idempotency keys (derived from scenario + step) and the outbox all apply. `OutboxQuiescence` waits for the consumers where the next step reads their effects; a failed event stops the run |
| Fresh hotel | Business day starts 30 days ago; every day: check-outs with card payment, bookings, cleaning and inspection, room assignment and check-ins, OOO/OOS, night audit (FDM); today: up to 14:52 (compressed into the part of today already past) |
| Later day | The missing days are played with the same routine (deterministic new bookings per date) and audited; nothing is deleted. Same day again: nothing |
| Picture | 30 occupied / 12 vacant; Dirty 6, Cleaning 4, Clean 20, Inspected 12; 108, 312 OOO, 213 OOS; 6 departures; 8 arrivals (3 unassigned; Amelia Foster in 208 at 15:20); 108's conflict with Lucas Price tomorrow — verified by `DemoTemplateSeedTests`. DND/MUR are not seeded: the privacy dimension arrives with 3.3 (v0.2) |

**Since task 2.9:** the seed also plays Harbor City Hotel (`HarborTemplateSeeder`, 7 routine days plus today's morning;
`HotelOperations` works for any `HotelProfile`) and then **freezes** both hotels as demo templates
(`IDemoTemplates.SnapshotAsync`): Aurora only right after a fresh seed (the one moment of the exact picture), Harbor
whenever its template is missing. A database seeded before task 2.9 needs `docker compose down -v` once. The template
hotel gained a technician (`technician@aurora.test`, TEC) and a general manager (`manager@aurora.test`, GM) for the
role switch.

**Hosted demo (2.15):** the frozen templates travel as a snapshot, `deploy/demo/demo-templates.json.gz` (`IDemoTemplates.ExportAsync`: each template's staged row-type texts, template day, time zone and the catalog signature; written by the seed test with `HOS_UPDATE_DEMO_TEMPLATES=1`, manual workflow "Demo templates"). In the `Demo` environment the one-shot `seed-templates` process (`IDemoTemplates.ImportAsync`) stages the rows and writes each template tenant from them with its own id prefix and no date shift, then registers it — idempotent, refused outside Demo, no virtual clock. The snapshot is never in an image; `compose.demo.yml` mounts it. Dates move only when a sandbox is cloned (today − template day).

The simulator below reuses `VirtualClock`, `SimulationApi`, `OutboxQuiescence` and `HotelOperations`.

## 6. Hotel Day Simulator (v0.2)

A **deterministic scenario engine** that runs real application commands — not an animation.

| Aspect | Design |
|---|---|
| Scenario | YAML/JSON script of timed steps: `at: "08:15", actor: Guest(room 214), command: PlaceOrder{…}` plus probabilistic generators with a fixed seed |
| Clock | Simulator drives a per-tenant **virtual clock** (`IClock` resolves virtual time for demo tenants under simulation) |
| Speed | 1×, 10×, 60× (1 simulated hour per real minute) |
| Execution | Each step dispatches the real command through the dispatcher with the actor's principal; idempotency keys derived from seed + step |
| Determinism | Same seed + same scenario → same sequence of commands; outcomes may differ only if a visitor interacts concurrently (by design) |
| Controls | Play/pause/speed, scenario picker, "jump to night audit" |
| Scope | Demo tenants only (T6); refused elsewhere |
| Bonus | The same scenarios run in CI as end-to-end smoke tests and generate data for automation dry-runs and KPI screens |

Scenarios (v0.2): "Busy morning" (departures, cleaning rush, early check-in), "Room service evening", "Broken AC" (repeat complaint → SLA breach → recovery signal; recovery in v0.3). v0.3 (task 4.8): "Concierge at work" — guests allow AI assistance, ask about breakfast, order "a {dish} and two colas" and ask for towels in Turkish (each only after their tap on Confirm), ask about a casino and pass it to reception, a guest without consent sees the opt-in card, Do not disturb through the chat; with the preset "AI concierge" (kitchen display, guest requests, concierge log).

**Current state (task 3.11, ADR-0032):** the simulator lives in `HospitalityOS.Simulation/DaySimulator` and is registered
only where demo sandboxes exist (Development, Testing, Demo; never Production or a process mode).
- *Clock:* `DemoClocks` keeps one timeline per simulated demo tenant (anchor + speed 1/10/60, 0 = paused; monotonic, never
  behind platform time); the application's `IClock` is a `TenantAwareClock` that answers the timeline inside that tenant's
  flows. Tokens, signed links, the sandbox expiry and outbox due times use `PlatformClock`. Responses of a simulated hotel
  carry `X-Hotel-Time`, which the apps use for countdowns.
- *Scenarios:* C# step lists in `ScenarioCatalog` (`busy-morning` 20 steps over 2¾ h, `room-service-evening` 28 steps over
  3 h, `broken-ac` 10 steps over 2 h) using requests with SLA and escalation, DND/MUR, room service to the bill, a late
  credit after check-out and the shift handover. Actors: the sandbox's seeded staff (REC, FDM, HK, HKS, MTS, TEC, KIT, SRV,
  FBM through `IDemoActorSessions`) and in-house guests (check-in QR → guest token); every step goes through the real HTTP
  endpoints. The seed picks the guests; the demo guest's stay (pinned, see above) is left out of every step — no check-out, move, payment or guest action, even on the day it departs (`Busy_morning_on_the_demo_guests_departure_day…`).
- *Controls:* `GET/POST/DELETE /api/demo/sandboxes/{id}/simulation`, `PUT …/speed`, `POST …/finish` (demo token; the
  sandbox's hotel). "Finish now" plays the rest at once, the clock jumping to each step.
- *Tests:* `DemoClocksTests` (speeds independent, monotonic, the application clock shifts only in a simulated flow),
  `HotelDaySimulatorTests` (every scenario replayed with the same seed in two sandboxes gives identical step logs; two
  tenants at 60× and 10× and a pause; a hotel's tenant and a template refused at Platform, Identity and the run),
  `DemoEnvironmentTests` (Production resolves no timeline). Nightly workflow **Simulation (nightly)** plays every scenario
  at 60× and compares with a jumped replay.

## 7. Recording the demo

Playwright scripts drive the presets and record videos/GIFs for README and landing page; re-run on each release so visuals never go stale.
