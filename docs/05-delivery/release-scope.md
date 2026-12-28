# Release Scope

Each release is complete, deployed (or runnable with one command), documented and presented (README, landing, video/GIFs, one technical article). Nothing half-done is shown; unfinished items are listed in the roadmap section of the README as "planned".

Assumed capacity: 15–20 h/week. Week numbers are cumulative from project start.

## v0.1 — "Live Operations Core" (target: week 15–16)

The goal: a reviewer sees a real PMS core with live cross-department updates, proven tenant isolation and solid concurrency, in a polished demo.

**In**
- Foundations: modular monolith skeleton, BuildingBlocks (dispatcher, Result, outbox/inbox with retry/backoff/failed+replay, idempotency, audit, tenant context, clock/business date), RLS, CI, Docker Compose, architecture + tenant isolation test suites.
- Platform: tenants, properties, seed template hotel, demo sandboxes (clone, TTL, cleanup, limits), sibling tenant.
- Identity: staff login (JWT + refresh), system role templates, scoped role assignments, permission enforcement, demo role switch (real JWTs).
- PropertySetup: settings, floors, room types, rooms.
- Reservations: one BAR rate plan per room type + derived plans (percent off), daily rates, inventory, availability search, create/modify/cancel, room assignment with `EXCLUDE` constraint, inventory conflicts from OOO.
- FrontDesk: check-in, check-out (transactional exception), walk-in, extension, room move (transactional exception), business date, **minimal night audit** (no-shows, room charges, date roll, daily snapshot).
- Billing: folio, room charges, manual charges, payments (recorded), reversals with limit.
- Guests: basic profile on reservation (name, email, language, VIP).
- Housekeeping: cleanliness dimension, departure/stayover tasks, assignment, mobile task list, inspection, simple priority (arrivals first, VIP).
- Maintenance: work orders (no photos), OOO/OOS with periods and conflicts.
- Insights: Live Room Board, basic Ops Timeline.
- Notifications: in-app notifications for assignments and conflicts.
- Frontend: staff app with Front Desk, Housekeeping, Maintenance, basic Management (timeline), Settings (property setup), Demo shell (role switcher, multi-panel with 2 presets, guided tour, isolation playground). EN + TR.
- Landing page v1 with Engineering Deep Dive (architecture, RLS, concurrency, outbox).
- Playwright: flows F-1 … F-5, F-11.

**Out (later)**: guest app, GuestServices/SLA, Dining, translation, simulator, AI, automation, KPIs, invitations, custom roles, photos, offline, multi-currency, split folio.

**Signature features shown**: Live Multi-Role Demo, Tenant Isolation Playground, Ops Timeline (basic).

## v0.2 — "Guest Experience" (target: week 24–25)

**In**
- Identity: guest access tokens (check-in QR + static room QR with verification), staff invitations (email via Mailpit), forgot password.
- GuestServices: service requests, routing, SLA policies, escalations, DND/MUR (privacy dimension), requests queue.
- Dining: menus (multilingual), room-service orders, KDS, runner flow, simple stock + low-stock alerts, charge on delivery.
- Concierge (partial): translation service with `SimulatedAiProvider` + optional Gemini (synthetic data only).
- Guests: preferences, consents, stay history.
- Housekeeping: DND deferral, request-driven tasks, smarter priority (early check-in requests).
- Maintenance: photos (`IFileStorage`) — done in task 3.10.
- Notifications: full notification center, shift handover.
- Simulation: Hotel Day Simulator v1 (3 scenarios, virtual clock, speed control).
- Frontend: guest app (EN, TR, DE, RU, AR/RTL), Kitchen and Service shells, F&B management, demo presets for room service and SLA.
- Playwright: F-6, F-7; simulator scenarios in nightly CI.

**Signature features added**: Hotel Day Simulator, Guest ↔ Staff Translation.

## v0.3 — "Secure AI Concierge" (target: week 30–31)

**In**
- Concierge: conversations, tool registry, two-phase confirmation, limits, PII redaction, injection test suite, manager logs, knowledge base, `SimulatedAiProvider` (default) + `GeminiAiProvider`.
- Guest Recovery Engine: signals (SLA breach, repeats, unresolved, reopen), risk score, recovery cases, GM workflow.
- Frontend: concierge chat with confirmation cards, recovery cases screen, demo preset "AI concierge order".
- Landing: deep dive section "Giving an LLM authority without trusting it".
- Playwright: F-8, F-9.

**Signature features added**: Secure AI Concierge, Guest Recovery Engine.

## v0.4 — "Automation" (target: week 37–38)

**In**
- Automation: DSL, form-based builder, templates, execution engine with loop/rate protection, versioning, dry-run, explainability links.
- Insights: full Ops Timeline (filters, 90-day payload retention) — done in task 5.4a: server-side filters by area, actor (people/automations/system), room and day, older pages back through the 90 days, automation runs on the timeline. KPI dashboard, reports and price suggestions moved to v0.5 (owner, 2026-12-27).
- Housekeeping: full smart sequencing (H5).
- Platform: feature flags UI; CSV import/export (rooms, rates, guests).
- Playwright: F-10.

**Signature features added**: Automation Builder + Dry-run, full Ops Timeline.

## Commercial track (accepted as a plan 2026-12-27 — tentative until a pilot hotel and a company exist)

Tasks, sizes, dependencies, decisions and pilot needs: roadmap.md, section "Commercial track". v0.4 is
"Automation" (KPIs and price suggestions moved to v0.5) and two releases are added before v1.0.

### v0.5 — "Insights & Revenue" (tentative)
**In**
- Insights from v0.4: KPI dashboard (Occupancy, ADR, RevPAR, pickup, F&B revenue, SLA metrics) and reports (5.6), rule-based price suggestions with reasons (5.7).
- Rates: rate plan kinds (BAR, non-refundable, breakfast included), seasons and day-of-week prices, restrictions (min/max
  stay, closed to arrival/departure, stop-sell), rule-based dynamic pricing (occupancy thresholds, lead time,
  floor/ceiling; suggestion only unless the property opts in to automatic apply, Q25), rate calendar UI.
- An ARI model (availability, rates, restrictions as versioned events) ready for a channel manager; mock channel only.

### v0.6 — "Payments & Accounting" (tentative)
**In**
- Payments in a new Payments module (plain `HttpClient`, Q27) behind a provider abstraction, simulated by default, a Turkish provider's **sandbox** (iyzico or PayTR, Q26):
  hosted payment page and tokens only (PCI DSS SAQ-A — card data never in our system); pre-authorisation at check-in,
  capture at check-out, refunds; optional "pay now" in the guest app; prepayment for non-refundable bookings;
  reconciliation. Charge to room stays the default.
- Accounting: departments and revenue codes, daily revenue by department, payments by method, tax report (VAT,
  accommodation tax), city ledger (accounts receivable), CSV/Excel export and an import format for Logo and Mikro.

**Not in**: real money (needs a company and a merchant agreement, Q33), physical card terminals. Nothing is described
as "compliant" (tax, KBS, TGA, e-invoice) without review by an accountant or lawyer (Q30).

## v1.0 — "SaaS Ready" (target: week 46–50)

**In**
- Self-service tenant onboarding wizard, plans/limits, tenant suspension and export.
- Custom roles (clone & edit templates), platform admin app, audited impersonation with MFA.
- GDPR/KVKK tools: data export, erasure/anonymisation, retention policies, consent reporting.
- Backup/restore runbook and drill; per-tenant export.
- Compliance & integration adapters with mocks: KBS, e-invoice (e-Fatura/e-Arşiv), channel manager, payment gateway interface.
  Replaced (owner, 2026-12-27) by the **Turkey compliance package** — TGA (Circular 2026/1), KBS,
  e-Invoice/e-Archive through a licensed integrator, Channex for OTAs; real connections only with a pilot hotel.
- Comprehensive night audit (configurable steps, reports, re-open rules).
- Offline queue for housekeeping/maintenance.
- Multi-currency (exchange-rate snapshot per entry) and split folio / routing.
- Security hardening pass (ASVS L1 checklist), load test report.

## After 1.0 (not committed)
Real channel manager integration, real payment gateway (both planned in the commercial track), spa/restaurant table booking, group bookings & allotments, city ledger (C3.4), native apps, ML-based pricing, visual automation editor, horizontal scaling with Redis backplane.
