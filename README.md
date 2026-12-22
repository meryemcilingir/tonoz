# Tonoz

Tonoz (toh-NOZ): Turkish for vault, the arched structure that carries the whole building.

**Live demo:** https://tonoz.app (coming soon: the hosted demo is not live yet).

> A multi-tenant, event-driven hotel operations platform for independent and boutique hotels: front desk,
> housekeeping, maintenance, F&B, guests and management working from **one live state**.

[![CI](https://github.com/meryemcilingir/hospitality-os/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/meryemcilingir/hospitality-os/actions/workflows/ci.yml)
[![E2E](https://github.com/meryemcilingir/hospitality-os/actions/workflows/e2e.yml/badge.svg?branch=main)](https://github.com/meryemcilingir/hospitality-os/actions/workflows/e2e.yml)
![Backend tests](https://img.shields.io/badge/backend%20tests-581%20passing-2ea44f)
[![Tenant isolation](https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fraw.githubusercontent.com%2Fmeryemcilingir%2Fhospitality-os%2Fmain%2Ffrontend%2Fapps%2Fstaff%2Fpublic%2Ftenant-isolation.json&query=%24.badge&label=tenant%20isolation&color=2ea44f)](frontend/apps/staff/public/tenant-isolation.json)
[![Licence: FSL-1.1-ALv2](https://img.shields.io/badge/licence-FSL--1.1--ALv2%20(source--available)-blue)](LICENSE.md)

<!-- The isolation badge reads frontend/apps/staff/public/tenant-isolation.json, written by the isolation suite and checked
     by CI on every push (task 2.11): it cannot show other numbers than the ones CI verified. The test count is still
     taken from the CI run summary by hand. -->

**Status:** Phase 1 (Core PMS) in progress — on top of the Phase 0 skeleton (multi-tenant backend with row-level
security, authentication, outbox/inbox, realtime, staff app sign-in), the backend now covers the whole guest lifecycle:
property setup, rates, inventory, availability, booking, modification and cancellation, room assignment, check-in,
walk-in, extension, room move, folio and check-out, and the night audit. The front-desk screens follow in Phase 1;
housekeeping and the other departments later. Everything below is marked **✅ built** or
**🗓 planned** — nothing planned is presented as done.

## Why this project

Small hotels coordinate departments through WhatsApp, paper and a legacy PMS. A guest checks out, but housekeeping
hears about it an hour later; a room goes out of order, but the front desk has already sold it. Tonoz gives
every department the same real-time picture, makes the hard invariants (never double-sell a room, never lose money,
never leak data between hotels) provable by tests, and later adds a secure AI concierge and safe automation.

It is also a portfolio project: every important decision is written down as an
[Architecture Decision Record](docs/adr/README.md), and the whole system runs locally with one command.

## Highlights

### Built today (Phase 0)
- ✅ **Defence-in-depth tenant isolation** — EF Core query filters **and** PostgreSQL row-level security (forced, also
  for the table owner); the API connects as a role without `BYPASSRLS`; missing tenant context fails closed.
  ([ADR-0002](docs/adr/0002-shared-schema-multitenancy-with-rls.md), [ADR-0012](docs/adr/0012-database-roles-for-rls.md))
- ✅ **Generic tenant isolation suite** — every endpoint is called with tenant A's session and tenant B's ids; any 5xx,
  leaked data, success with foreign ids or change in B's rows fails CI. New endpoints are covered automatically.
- ✅ **Secure sign-in** — JWT access tokens kept in memory only, rotating refresh tokens in an httpOnly cookie with
  reuse detection, permission-based authorization checked at startup for every endpoint.
  ([ADR-0013](docs/adr/0013-tenantless-sign-in-flow.md))
- ✅ **Transactional outbox/inbox without a broker** — events committed with the state change, idempotent consumers,
  backoff, failed-message replay. ([ADR-0003](docs/adr/0003-minimal-outbox-inbox.md))
- ✅ **Idempotency keys and audit log** — duplicate commands replay the stored result; before/after audit entries in
  monthly partitions.
- ✅ **Realtime** — SignalR hub with server-side groups; a test proves tenant B never receives tenant A's messages.
- ✅ **Staff app foundation** — Angular (zoneless, signals), login, property picker, permission directive, EN/TR at
  runtime, live connection indicator, API client generated from the OpenAPI contract.
- ✅ **Architecture tests** — modules may only talk through their `Contracts`; deliberate violations prove the rules
  fail. ([ADR-0001](docs/adr/0001-modular-monolith.md))

### Built in Phase 1 so far (backend, API only)
- ✅ **Property setup** — settings, floors, room types, rooms; template hotel "Aurora Boutique Hotel" (42 rooms) in the dev seed.
- ✅ **Rates and inventory** — BAR + derived percent-off plans, rate grid; 730-night room-type inventory kept in sync by
  events, with a daily job whose platform role can read only two columns.
- ✅ **Never double-sell (inventory)** — booking consumes inventory with optimistic concurrency; the test
  `R1_parallel_bookings_for_last_room_only_one_succeeds` fires 20 parallel requests for the last room: exactly one wins.
- ✅ **Availability search** — rooms left and prices per rate plan; p95 well under 300 ms on the template hotel (tested).
- ✅ **Never double-assign a room** — a PostgreSQL `EXCLUDE` constraint is the final guard; a raw SQL insert and
  parallel assignments prove it.
- ✅ **Atomic stay operations** — check-in, walk-in, extension, room move and check-out commit across modules or not at
  all; fault-injection tests break each one in either module. ([ADR-0016](docs/adr/0016-stay-lifecycle-operations-are-atomic.md))
- ✅ **Append-only folio** — the database role cannot update or delete ledger entries; corrections are reversals.
  ([ADR-0010](docs/adr/0010-append-only-folio.md))
- ✅ **Resumable night audit** — five persisted steps; a crash half-way resumes, and each room charge is posted once.

### Built in Phase 2 so far
- ✅ **Live Room Board and Command Center** — the four room dimensions projected from events; a check-out in another
  session reaches the board 85 ms after the commit (Playwright, criterion < 1 s); resync after a dropped connection.
  ![Command Center](docs/design/screenshots/command-center-light.png)
- ✅ **Ops Timeline** — every operational event as a readable EN/TR entry, live, with gap-free catch-up by sequence.
- ✅ **Front desk** — dashboard (arrivals with and without a room, departures, in house, conflicts, ready rooms),
  availability calendar, booking wizard with "just sold" alternatives, room assignment, check-in/out, walk-in,
  extension, room move, stay with folio, night audit wizard; flows F-1, F-4 and F-5 pass in Playwright.
- ✅ **Demo hotel with history** — `docker compose up` plays 30 days of Aurora Boutique Hotel through the real API on a
  virtual clock (≈ 120 reservations, in-house guests, folios, night audits).
- ✅ **Housekeeping and maintenance backends** — cleanliness, cleaning tasks, work orders, out-of-order periods with
  conflict detection (API; screens planned).

### Planned
| Feature | Release |
|---|---|
| 🗓 Housekeeping and maintenance apps (mobile screens) | v0.1 |
| 🗓 **Live Multi-Role Demo** — switch roles in one click and watch panels react | v0.1 |
| ✅ **Tenant Isolation Playground** — two hotels, provably unable to see each other (`/demo/isolation`) | v0.1 |
| 🗓 Guest app (QR, EN/TR/DE/RU/AR with RTL), room service, service requests with SLA | v0.2 |
| 🗓 **Hotel Day Simulator** and guest ↔ staff translation | v0.2 |
| 🗓 **Secure AI Concierge** — tool calling with confirmation, limits and redaction; Guest Recovery Engine | v0.3 |
| 🗓 **Automation Builder with dry-run**, KPIs and reports | v0.4 |
| 🗓 Self-service onboarding, custom roles, privacy tools, platform admin | v1.0 |

## Architecture

A **modular monolith**: one deployable, fifteen modules with their own PostgreSQL schema, talking to each other only
through `Contracts` (queries) and integration events (outbox). Vertical slices inside each module; a small in-house
dispatcher instead of MediatR ([ADR-0008](docs/adr/0008-own-dispatcher-no-mediatr.md)).

```mermaid
flowchart LR
    subgraph Clients
        Staff["Staff app<br/>Angular · Nx"]
        Guest["Guest app<br/>(planned v0.2)"]
    end

    subgraph Edge["nginx (same origin)"]
        Proxy["/api · /hubs"]
    end

    subgraph API["ASP.NET Core API — modular monolith (.NET 10)"]
        direction TB
        Pipeline["Auth · tenant context · permission policy<br/>dispatcher: logging → validation → transaction → idempotency"]
        subgraph Modules
            Platform["Platform ✅"]
            Identity["Identity ✅"]
            PropertySetup["PropertySetup"]
            Planned["Reservations · FrontDesk · Billing · Housekeeping ·<br/>Maintenance · Guests · … (planned)"]
        end
        Outbox["Outbox processor ✅"]
        Hub["SignalR OperationsHub ✅"]
    end

    subgraph DB["PostgreSQL 18"]
        Schemas["Schema per module<br/>forced row-level security<br/>outbox · inbox · audit"]
    end

    Staff --> Proxy
    Guest -.-> Proxy
    Proxy --> Pipeline
    Proxy <--> Hub
    Pipeline --> Modules
    Modules -->|"state + event in one transaction<br/>(role hos_app, RLS)"| Schemas
    Outbox -->|"claim (hos_platform)"| Schemas
    Outbox -->|"handle per tenant (hos_app)"| Modules
    Modules -->|notify| Hub
    API -.->|"OTLP"| Aspire["Aspire Dashboard<br/>logs · traces · metrics"]
```

Read more: [architecture overview](docs/01-architecture/architecture-overview.md) ·
[modules](docs/01-architecture/modules.md) · [multi-tenancy](docs/01-architecture/multi-tenancy.md) ·
[messaging](docs/01-architecture/messaging-and-consistency.md) · [security](docs/01-architecture/security-and-authorization.md) ·
[frontend](docs/04-frontend/frontend-architecture.md).

## Tech stack

| Area | Choice |
|---|---|
| Backend | .NET 10, ASP.NET Core Minimal APIs, FluentValidation, own dispatcher |
| Persistence | PostgreSQL 18, EF Core 10, schema per module, row-level security, three database roles |
| Messaging | Transactional outbox/inbox in PostgreSQL (`LISTEN/NOTIFY` + polling), no broker |
| Realtime | SignalR |
| Auth | ASP.NET Core Identity password hashing, JWT + rotating refresh tokens, permission-based authorization |
| Frontend | Angular 22 (standalone, zoneless, signals), Nx, NgRx SignalStore, Angular Material + CDK, Tailwind CSS, Transloco |
| API client | Generated from OpenAPI with ng-openapi-gen; contract checked in CI |
| Testing | xUnit v3, Testcontainers (real PostgreSQL), NetArchTest, Vitest, Playwright |
| Observability | Serilog, OpenTelemetry, .NET Aspire Dashboard |
| Delivery | Docker Compose, GitHub Actions |

Not used, on purpose: MediatR, AutoMapper, MassTransit, message brokers, microservices, Kubernetes — see the ADRs.

## Run locally

Prerequisites: Docker with Compose v2. For development also .NET SDK 10.0.1xx (pinned in `backend/global.json`) and
Node.js 24+.

```bash
cp .env.example .env            # then replace every "change-me" with a random value (command in the file)
docker compose up -d --wait     # PostgreSQL, demo data (one-shot "seed"), API, staff app, Aspire Dashboard
./scripts/seed-dev.sh           # later days: bring the demo hotel up to today (Windows: ./scripts/seed-dev.ps1)
```

On an empty database the one-shot `seed` service plays 30 days of the template hotel "Aurora Boutique Hotel" through
the real API on a virtual clock (≈ 120 reservations, in-house guests, folios with room charges, housekeeping,
out-of-order rooms, a night audit every night) and the API starts afterwards; on a later day it plays the missing days.
A database from before this change has no history: `docker compose down -v` once (deletes local data).

Open http://localhost:4200 and sign in as `reception@aurora.test` (lands in Aurora Boutique Hotel) or
`owner@aurora.test` (organisation level → property picker); password `Aurora-Demo-2026!` (local seed only). Staff the
seed acts as: `frontoffice@`, `hk.supervisor@`, `housekeeper@`, `maintenance@aurora.test` (same password).

| Service | URL |
|---|---|
| Staff app | http://localhost:4200 |
| API | http://localhost:8080 (`/health/live`, `/health/ready`; OpenAPI at `/openapi/v1.json` in Development) |
| Aspire Dashboard (logs, traces, metrics) | http://localhost:18888 — log in with `DASHBOARD_BROWSER_TOKEN` from `.env` |
| PostgreSQL | localhost:5432 — the API connects as `hos_app` (no superuser, RLS enforced), migrations as `hos_migrator` |

Database roles are created on the first start of an empty volume; after changing their passwords run
`docker compose down -v` once (deletes local data).

## Tests

```bash
cd backend  && dotnet test                                   # unit, architecture, integration (Testcontainers: needs Docker)
cd frontend && npm ci && npx nx run-many -t lint test build  # lint, Vitest, build
cd frontend && npm run e2e:clean                             # Playwright on a clean stack of its own (one command)
cd frontend && npx nx e2e staff-e2e                          # Playwright against the running compose stack
```

**E2E locally.** The flows create guests, stays and sold-out nights, so the development database drifts with every
run and later runs start to fail on data an earlier run left behind. `npm run e2e:clean` avoids that: it creates a
separate Docker Compose project (`hospitality-os-e2e`, its own volume and ports — staff app on
http://localhost:54200), seeds it for today exactly as CI does, runs the whole suite and removes the project again.
The development stack on the usual ports keeps running (on a machine short of memory, `docker compose stop` it first).
Needs Docker, `.env` and `npx playwright install chromium` once. Options: `npm run e2e:clean -- --keep` leaves the E2E
stack running for a look afterwards (`docker compose -p hospitality-os-e2e down -v` removes it); other arguments go to
Playwright, e.g. `npm run e2e:clean -- --grep F-2`.

| Suite | What it proves |
|---|---|
| Tenant isolation | Every endpoint with foreign ids; forced RLS on every tenant table; pooled-connection leakage; realtime groups; every `SECURITY DEFINER` function has a safe `search_path` |
| Architecture | Module boundaries, Contracts free of infrastructure, acyclic module graph |
| Identity | Login, lockout, refresh rotation and reuse detection, parallel refresh, property selection, role templates vs. the documented permission matrix |
| Messaging | Crash before publish, duplicate delivery, poison messages, parallel processors |
| API contract | The committed OpenAPI document matches the endpoints; the generated client matches the document |
| E2E | Flows F-1…F-5 and F-11 (booking to check-in, check-out to clean room, out-of-order conflict, last room, night audit, demo first visit), live board, sign-in, load error / offline / Turkish states, axe on every screen (light/dark, 1440/360 px); the landing page (prerendered head, every axe violation fails, no third-party request or cookie) and Lighthouse ≥ 95 for performance, accessibility and SEO |

CI runs all of it on every push ([ci.yml](.github/workflows/ci.yml), [e2e.yml](.github/workflows/e2e.yml)); the run
summary shows the tenant isolation report.

## Documentation and decisions

- [Product specification](docs/00-overview/product-spec.md) · [glossary](docs/00-overview/glossary.md) ·
  [open questions](docs/00-overview/open-questions.md)
- [Architecture Decision Records](docs/adr/README.md) — 15 so far, e.g. modular monolith, shared schema + RLS,
  own outbox, append-only folio, tenant-less sign-in, Angular Material instead of PrimeNG
- [Business rules](docs/02-domain/business-rules.md) with IDs referenced by test names
  (e.g. `T7_directory_answers_only_in_the_verified_sign_in_unit_of_work`)
- [Docs index](docs/README.md)

## Roadmap

| Phase | Ends with | Status |
|---|---|---|
| 0 — Foundations | Walking skeleton with isolation, auth, outbox, realtime, staff app shell and design system | ✅ done |
| 1 — Core PMS | Reservations → stay → folio → night audit | ◐ backend done; front-desk UI (1.13) and showcase (1.14) open |
| 2 — Live Operations & Demo | **v0.1** | ◐ in progress (housekeeping, maintenance, room board and timeline backends) |
| 3 — Guest Experience | **v0.2** | 🗓 planned |
| 4 — Secure AI & Recovery | **v0.3** | 🗓 planned |
| 5 — Automation & Insights | **v0.4** | 🗓 planned |
| 6 — SaaS Readiness | **v1.0** | 🗓 planned |

Details: [roadmap](docs/05-delivery/roadmap.md) (tasks and acceptance criteria) ·
[release scope](docs/05-delivery/release-scope.md) · [changelog](CHANGELOG.md).

## Licence

[FSL-1.1-ALv2](LICENSE.md) — **source-available, not open source**: you may read, run and modify the code for any
purpose except offering a competing product; each version becomes Apache 2.0 two years after its release
([ADR-0011](docs/adr/0011-fsl-license.md)).
