# Tonoz

**A live operations board for independent hotels.** Tonoz is a multi-tenant, event-driven hotel operations system for
independent and boutique hotels of 20–150 rooms: front desk, housekeeping, maintenance and management work from one
live state, and a change in one department shows on every other screen within a second. When a guest checks out, the
room is on the housekeeper's phone the moment the front desk confirms it; when the housekeeper finishes, the front
desk board turns clean without a reload. The hard rules — never double-sell a room, never lose a cent on a folio,
never show one hotel group's data to another — are enforced by the database and proven by tests in CI.

**Live demo:** coming soon (the hosted demo waits for server capacity). Until then: the
[one-minute video](docs/media/product-video.mp4) or the demo on your own machine (three commands below).

[![CI](https://github.com/meryemcilingir/tonoz/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/meryemcilingir/tonoz/actions/workflows/ci.yml)
[![E2E](https://github.com/meryemcilingir/tonoz/actions/workflows/e2e.yml/badge.svg?branch=main)](https://github.com/meryemcilingir/tonoz/actions/workflows/e2e.yml)
[![Backend tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fmeryemcilingir%2Ftonoz%2Fbadges%2Fbackend-tests.json)](https://github.com/meryemcilingir/tonoz/actions/workflows/ci.yml?query=branch%3Amain)
[![Tenant isolation](https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fraw.githubusercontent.com%2Fmeryemcilingir%2Ftonoz%2Fmain%2Ffrontend%2Fapps%2Fstaff%2Fpublic%2Ftenant-isolation.json&query=%24.badge&label=tenant%20isolation&color=2ea44f)](frontend/apps/staff/public/tenant-isolation.json)
[![Licence: FSL-1.1-ALv2](https://img.shields.io/badge/licence-FSL--1.1--ALv2%20(source--available)-blue)](LICENSE.md)

<!-- The isolation badge reads frontend/apps/staff/public/tenant-isolation.json, written by the isolation suite and checked
     by CI on every push (task 2.11): it cannot show other numbers than the ones CI verified. The test count badge reads
     backend-tests.json on the `badges` branch, written by CI from the test run summary of every push to main. -->

| Automation (v0.4) |
|---|
| ![The general manager makes a rule from the template "VIP check-in → welcome amenities", tests it on the last 30 days — how often it would have run, nothing carried out — and switches it on; a VIP checks in, and the welcome amenities request appears in the guest request queue marked "Created by automation" with the rule's name and version](docs/media/automation.gif) |

| AI concierge (v0.3) | Handover to reception (v0.3) | Guest recovery (v0.3) |
|---|---|---|
| ![The guest opens the AI concierge: an opt-in card first; breakfast time answered from the hotel's own information; two extra towels proposed as a card and, after the tap on Confirm, in the general manager's request queue at once](docs/media/concierge.gif) | ![The guest asks whether there is a casino; the concierge says it does not know and offers reception; after Confirm the question with a summary of the chat is in the queue](docs/media/concierge-handover.gif) | ![The guest reports the broken air conditioning, and half an hour later writes again, unhappy; a recovery case reaches the general manager, who sees the repeat request, the missed response time and the unhappy words and records a complimentary dessert](docs/media/guest-recovery.gif) |

| Guest request (v0.2) | Room service (v0.2) | Live sync (v0.1) |
|---|---|---|
| ![The guest opens the guest app from the check-in QR and reports that the air conditioning is not working; the maintenance supervisor's queue shows it at once with its SLA, and half an hour later on the demo hotel's clock it escalates](docs/media/guest-request.gif) | ![The guest orders a lentil soup; their celery allergy is marked on the dish and confirmed before ordering; the kitchen display shows the ticket live with the allergy and no name, and the guest's phone follows when the kitchen accepts](docs/media/room-service.gif) | ![The housekeeper completes a room on the phone; the front desk's Room Board beside it turns the room clean without a reload](docs/media/live-sync.gif) |

Recorded in CI on the Demo environment by a Playwright script ([how](docs/media/README.md)).

## Key features

- **Command Center and Room Board** — every room's occupancy, cleanliness, service state (out of order / out of
  service) and privacy request as separate signals ([ADR-0005](docs/adr/0005-room-status-dimensions.md)), with the
  rooms that need someone at the top; live, and catching up after a lost connection.
- **Front desk** — arrivals, departures and in-house guests, availability calendar, booking wizard, room assignment with
  suggestions, check-in, walk-in, extension, room move, check-out with an append-only folio
  ([ADR-0010](docs/adr/0010-append-only-folio.md)).
- **Housekeeping on the phone** — tasks in priority order (arrivals and their expected time first), one large button
  per step, inspection by the supervisor.
- **Maintenance** — work orders, out-of-order and out-of-service periods, and the reservations they affect.
- **Night audit** — five resumable steps: no-shows, room charges (posted once, even after a crash), the day's figures,
  the next business date.
- **Ops Timeline and notifications** — every operational event as a readable entry (EN/TR), and the bell for what
  concerns you.
- **Live multi-role demo** — every visitor gets a private copy of a hotel in under two seconds and watches three
  roles side by side; the **Tenant Isolation Playground** shows another hotel's data staying out of reach
  ([ADR-0006](docs/adr/0006-demo-sandbox-as-tenant.md), [ADR-0007](docs/adr/0007-demo-auth-real-jwt.md),
  [ADR-0018](docs/adr/0018-demo-sandbox-cloning.md)).
- **Guest app** (v0.2) — opened from the check-in QR, in English, Turkish, German, Russian and Arabic (right to left):
  requests with SLAs and escalation, room service with the guest's allergies confirmed, the bill live, privacy and
  consents.
- **AI concierge** (v0.3, [ADR-0033](docs/adr/0033-ai-concierge-grounded-confirmed-limited.md)) — answers only from the
  hotel's own information, every action a card carried out only by the guest's tap, personal data replaced before any
  AI call, emergencies straight to reception; 34 injection attempts must fail on every push.
- **Guest recovery** (v0.3, [ADR-0034](docs/adr/0034-guest-recovery-engine.md)) — repeated or late requests and unhappy
  words raise a stay's risk; one case reaches the general manager before check-out, with folio credits under limits.
- **Automation** (v0.4, [ADR-0035](docs/adr/0035-automation-engine-rules-act-as-their-owner.md)) — managers write rules as sentences ("when a
  VIP checks in, then ask for welcome amenities") from six templates, test them on the last 30 days before switching
  them on, and every request, task or work order a rule created says so; a rule acts only with the permissions of the
  manager who saved it, loops are refused before saving and stopped at run time, and runs are limited per hour.
- **Staff app** in English and Turkish, light and dark, from 360 px phones to desktops; checked with axe on every screen.

![Command Center](docs/design/screenshots/command-center-light.png)

## Architecture

A **modular monolith** ([ADR-0001](docs/adr/0001-modular-monolith.md)): one deployable, fourteen modules (Platform, Identity,
PropertySetup, Reservations, FrontDesk, Billing, Housekeeping, Maintenance, Insights, Notifications, Guests,
GuestServices, Dining, Concierge), each with its own
PostgreSQL schema. Modules talk only through their `Contracts` (queries) and integration events; architecture tests
fail the build otherwise. Vertical slices inside each module, a small own dispatcher instead of MediatR
([ADR-0008](docs/adr/0008-own-dispatcher-no-mediatr.md)).

```mermaid
flowchart LR
    subgraph Clients
        Staff["Staff app<br/>Angular · Nx"]
        Landing["Landing page<br/>prerendered"]
    end

    subgraph Edge["nginx (same origin)"]
        Proxy["/api · /hubs"]
    end

    subgraph API["ASP.NET Core API — modular monolith (.NET 10)"]
        direction TB
        Pipeline["Auth · tenant context · permission policy<br/>dispatcher: logging → validation → transaction → idempotency"]
        Modules["14 modules<br/>Reservations · FrontDesk · Billing · Housekeeping ·<br/>Maintenance · Insights · Notifications · …"]
        Outbox["Outbox processor"]
        Hub["SignalR hub"]
    end

    subgraph DB["PostgreSQL 18"]
        Schemas["Schema per module<br/>forced row-level security<br/>outbox · inbox · audit"]
    end

    Staff --> Proxy
    Landing -.- Proxy
    Proxy --> Pipeline
    Proxy <--> Hub
    Pipeline --> Modules
    Modules -->|"state + event in one transaction<br/>(role hos_app, RLS)"| Schemas
    Outbox -->|"claim (hos_platform)"| Schemas
    Outbox -->|"handle per tenant (hos_app)"| Modules
    Modules -->|"after commit"| Hub
    API -.->|"OTLP"| Aspire["Aspire Dashboard<br/>logs · traces · metrics"]
```

| Decision | Why | Record |
|---|---|---|
| Shared schema, PostgreSQL row-level security | Isolation enforced by the database, under a role that cannot bypass it, on top of EF Core filters | [ADR-0002](docs/adr/0002-shared-schema-multitenancy-with-rls.md), [ADR-0012](docs/adr/0012-database-roles-for-rls.md) |
| Own outbox and inbox, no broker | A state change and its event commit together; every consumer is idempotent | [ADR-0003](docs/adr/0003-minimal-outbox-inbox.md) |
| Atomic stay operations | Check-in, room move and check-out commit across modules or not at all | [ADR-0016](docs/adr/0016-stay-lifecycle-operations-are-atomic.md) |
| Append-only folio | The database role cannot update or delete ledger entries; corrections are reversals | [ADR-0010](docs/adr/0010-append-only-folio.md) |
| Tenant-less sign-in | One login, then a tenant and property chosen inside a verified unit of work | [ADR-0013](docs/adr/0013-tenantless-sign-in-flow.md) |
| Demo sandbox as a tenant, real JWTs | The demo runs the real code paths, not a mock | [ADR-0006](docs/adr/0006-demo-sandbox-as-tenant.md), [ADR-0007](docs/adr/0007-demo-auth-real-jwt.md) |
| Angular Material + CDK, themed by tokens | Accessible components; colours and sizes only from design tokens | [ADR-0015](docs/adr/0015-angular-material-instead-of-primeng.md) |

All 19 decisions: [docs/adr](docs/adr/README.md). Read more: [architecture overview](docs/01-architecture/architecture-overview.md)
· [multi-tenancy](docs/01-architecture/multi-tenancy.md) · [messaging](docs/01-architecture/messaging-and-consistency.md)
· [realtime](docs/01-architecture/realtime.md) · [security](docs/01-architecture/security-and-authorization.md)
· [frontend](docs/04-frontend/frontend-architecture.md) · [deployment](docs/05-delivery/deployment.md).

**Stack:** .NET 10 (Minimal APIs, EF Core, FluentValidation), PostgreSQL 18, SignalR, Angular (zoneless, signals) in
Nx with NgRx SignalStore, Angular Material, Tailwind CSS and Transloco; xUnit, Testcontainers, NetArchTest, Vitest,
Playwright, axe; Serilog, OpenTelemetry, Aspire Dashboard; Docker Compose and GitHub Actions. Not used, on purpose:
MediatR, AutoMapper, MassTransit, message brokers, microservices, Kubernetes.

## Run locally

Needs Docker with Compose v2.

```bash
git clone https://github.com/meryemcilingir/tonoz.git && cd tonoz
cp .env.example .env            # replace every "change-me" with a random value: openssl rand -base64 32
docker compose up -d --wait     # PostgreSQL, demo data, API, staff app, Aspire Dashboard
```

The first start plays 30 days of the demo hotel "Aurora Boutique Hotel" through the real API on a virtual clock (about
two minutes); on a later day `./scripts/seed-dev.sh` (Windows: `scripts/seed-dev.ps1`) brings it up to today. Open
http://localhost:4200 for the landing page, http://localhost:4200/demo for the multi-role demo, or sign in at
http://localhost:4200/login.

| Service | URL |
|---|---|
| Staff app and landing page | http://localhost:4200 |
| Guest app (open it from a guest QR: Guest QR on an in-house stay) | http://localhost:4300 |
| API | http://localhost:8080 (`/health/ready`; OpenAPI at `/openapi/v1.json` in Development) |
| Aspire Dashboard | http://localhost:18888 (token: `DASHBOARD_BROWSER_TOKEN` in `.env`) |

**Demo accounts — local demo data only.** They exist only in the development seed (`scripts/seed/dev-seed.sql`), never
in a production database. Password for all: `Aurora-Demo-2026!`

| Account | Role |
|---|---|
| `reception@aurora.test` | Receptionist |
| `frontoffice@aurora.test` | Front office manager (night audit) |
| `hk.supervisor@aurora.test` | Housekeeping supervisor |
| `housekeeper@aurora.test` | Housekeeper (try it at 360 px) |
| `maintenance@aurora.test` | Maintenance supervisor |
| `owner@aurora.test` | Owner, organisation level (property picker) |

For development (.NET SDK from `backend/global.json`, Node.js 24+): [CLAUDE.md §8](CLAUDE.md) lists every command.

## How it is tested

| Layer | What it proves |
|---|---|
| **Tenant isolation suite** | Every endpoint is called with one hotel group's session and another's ids — 175 checks across 143 endpoints, 0 leaks on the last push (the badge reads CI's own report); a check counts only when the request reached the code that must refuse the other tenant (a validation error or a missing permission is a failure, not "no leak"). New endpoints are covered automatically; forced RLS on every tenant table; pooled-connection leakage; realtime groups |
| **Business rules against real PostgreSQL** | Testcontainers, no in-memory fakes: e.g. `R1_parallel_bookings_for_last_room_only_one_succeeds` fires 20 parallel bookings at the last room, exactly one wins; fault injection breaks each atomic stay operation in either module |
| **Architecture tests** | Module boundaries, `Contracts` free of infrastructure, an acyclic module graph; deliberate violations prove the rules fail |
| **End-to-end (Playwright)** | Flows F-1…F-5 and F-11 through the real stack, live board latency (< 1 s after the commit), reconnect and catch-up, error/offline/Turkish states, axe on every screen in light/dark at 1440/360 px, the landing page with Lighthouse ≥ 95 |
| **Shuffled E2E, zero retries** | `retries: 0` everywhere; the [E2E shuffled](.github/workflows/e2e-shuffled.yml) workflow runs the suite in random orders, one test per run: a test that passes only in one order or only on a second try fails. Every test owns its rooms; the night audit runs in a sandbox of its own |

The backend tests (unit, architecture, integration; count in the badge above) and the E2E suite run on every push
([ci.yml](.github/workflows/ci.yml), [e2e.yml](.github/workflows/e2e.yml)). Test names carry the rule they prove
([business rules](docs/02-domain/business-rules.md)).

## Roadmap

v0.4.1 "Automation" is this release ([changelog](CHANGELOG.md); v0.4.1 lets the front desk sell last night between midnight and the night audit), after v0.1 "Live Operations Core", v0.2 "Guest
Experience" and v0.3 "Secure AI Concierge". Next: v1.0 ready for many hotels. Details: [roadmap](docs/05-delivery/roadmap.md) · [release scope](docs/05-delivery/release-scope.md).

## Licence

[FSL-1.1-ALv2](LICENSE.md) — **source-available, not open source**: you may read, run and modify the code for any
purpose except offering a competing product; each version becomes Apache 2.0 two years after its release
([ADR-0011](docs/adr/0011-fsl-license.md)). The internal code name HospitalityOS (`hos`) remains in namespaces and
image names ([ADR-0019](docs/adr/0019-product-name-vs-internal-code-name.md)).
