# CLAUDE.md — Tonoz

Entry point for AI-assisted development on this repository. Read this file fully at the start of every session, then read only the docs relevant to the task at hand.

## 1. What this project is

Tonoz (product name, https://tonoz.app; internal code name HospitalityOS / `hos`, ADR-0019) is a **multi-tenant, event-driven Hospitality Management & Operations System** for independent and boutique hotels (20–150 rooms) and small chains. Six operational interfaces — Guest, Front Desk, F&B, Housekeeping, Maintenance, Management — share one live state through a common backend and trigger each other in real time. A Platform Admin interface serves the SaaS operator.

It is built by a single developer at zero budget with two goals:
1. **Portfolio** for EU/UK software consultancies and B2B SaaS companies (primary).
2. **Commercial product** later (secondary).

Consequences of these goals: everything that is visible must be finished and polished; every important technical decision must be explainable (ADRs); the system must run locally with one command.

Product specification: `docs/00-overview/product-spec.md`.

## 2. Language rules

- Code, identifiers, comments, commit messages, documentation, ADRs: **English**.
- Conversation with the project owner: **Turkish**.
- UI: English default, Turkish second. Guest UI also supports DE, RU, AR (AR is RTL).

## 3. Tech stack (finalized)

Do not change, replace or add to this list without an ADR approved by the owner. Proposed but not yet approved libraries are listed in `docs/00-overview/open-questions.md`.

| Area | Choice |
|---|---|
| Backend | .NET 10 (LTS), ASP.NET Core Web API (Minimal APIs per feature) |
| Validation | FluentValidation (one validator per command, run by the dispatcher pipeline) |
| Architecture | Modular Monolith, Vertical Slice inside modules, rich domain only where complexity demands |
| Persistence | PostgreSQL, EF Core, one schema per module, RLS for tenant isolation |
| Messaging | In-process dispatcher (own, minimal), Transactional Outbox/Inbox in PostgreSQL, no broker |
| Realtime | SignalR (single instance; Redis backplane only when scaling is needed) |
| Auth | ASP.NET Core Identity + JWT access/refresh tokens; permission-based authorization |
| Mapping | Mapperly (source generator) or hand-written mapping |
| AI | Provider abstraction: `GeminiAiProvider` + deterministic `SimulatedAiProvider` |
| Frontend | Angular (latest stable; standalone, signals, zoneless, new control flow), Nx monorepo |
| UI components | Angular Material + CDK (ADR-0015), wrapped by `libs/shared/ui`; themed only through Material 3 tokens (Sass theme API + `--mat-sys-*` CSS variables), no `::ng-deep` |
| Styling | Tailwind CSS for layout/utilities + CSS variables for design tokens (dark mode, tenant accent) |
| Frontend state | NgRx SignalStore for feature stores; plain signals for local component state |
| Frontend i18n | Transloco (runtime language switch, lazy-loaded translations) |
| API client | Generated from OpenAPI with ng-openapi-gen (Q5, task 0.12a); contract `frontend/libs/shared/api-client/openapi.json` checked by a backend test |
| Testing | xUnit, Testcontainers (real PostgreSQL), NetArchTest, Vitest (frontend unit, via Angular's unit-test builder), Playwright, axe-core via `@axe-core/playwright` (Q17) |
| Observability | Serilog + OpenTelemetry; .NET Aspire Dashboard (standalone container) as local dev UI |
| Delivery | Docker Compose, GitHub Actions |
| License | FSL-1.1-ALv2, described as **source-available**, not open source |

Not used, on purpose: MediatR, AutoMapper, MassTransit (license changes; we keep a minimal own dispatcher — see ADR-0008), microservices, message brokers, Kubernetes.

## 4. Where to find things

| Need | Read |
|---|---|
| What we are building, for whom, non-goals | `docs/00-overview/product-spec.md` |
| Hotel terminology (ADR, RevPAR, OOO, business date…) | `docs/00-overview/glossary.md` |
| Undecided topics | `docs/00-overview/open-questions.md` |
| Architecture overview and module rules | `docs/01-architecture/architecture-overview.md` |
| Modules, boundaries, dependencies | `docs/01-architecture/modules.md` |
| Multi-tenancy and isolation | `docs/01-architecture/multi-tenancy.md` |
| AuthN/AuthZ, roles, permission matrix | `docs/01-architecture/security-and-authorization.md` |
| Outbox/inbox, consistency, transactions | `docs/01-architecture/messaging-and-consistency.md` |
| Persistence conventions, money, time | `docs/01-architecture/data-and-persistence.md` |
| SignalR and resync | `docs/01-architecture/realtime.md` |
| AI Concierge | `docs/01-architecture/ai-concierge.md` |
| Automation engine | `docs/01-architecture/automation-engine.md` |
| Demo sandbox and simulator | `docs/01-architecture/demo-and-simulation.md` |
| Logging, tracing, testing strategy | `docs/01-architecture/observability-and-testing.md` |
| Entities and relationships | `docs/02-domain/entities.md` |
| Business rules and invariants (with IDs) | `docs/02-domain/business-rules.md` |
| Integration event catalog | `docs/02-domain/domain-events.md` |
| Per-module working docs | `docs/03-modules/` (created when a module is started, from `_template.md`) |
| Frontend architecture | `docs/04-frontend/frontend-architecture.md` |
| Apps, pages, user flows | `docs/04-frontend/apps-pages-and-flows.md` |
| What is in each release | `docs/05-delivery/release-scope.md` |
| Phases, tasks, acceptance criteria | `docs/05-delivery/roadmap.md` |
| Repository and solution layout | `docs/05-delivery/repository-structure.md` |
| Coding, git and naming conventions | `docs/05-delivery/conventions.md` |
| Production images, compose file, migration step, deploy order | `docs/05-delivery/deployment.md` |
| Definition of Done | `docs/05-delivery/definition-of-done.md` |
| Why a decision was made | `docs/adr/` |

## 5. Non-negotiable rules

### Scope
- Do not add features, modules, libraries, services or infrastructure that are not in the docs. Propose them to the owner first.
- Work only on the active phase in `docs/05-delivery/roadmap.md` unless asked otherwise.
- If a task reveals a missing decision, stop and ask; if asked to, draft an ADR with status `Proposed`.

### Module boundaries
- A module may reference another module **only** through its `*.Contracts` project.
- Never query or write another module's tables, never reference its `Domain` or `Infrastructure` types.
- Synchronous calls between modules are queries, except: (a) the atomic stay operations listed in ADR-0016 (supersedes ADR-0004), and (b) orchestrators (Night Audit, Concierge, Automation, Simulation) that call public commands as separate, idempotent steps.
- Every other cross-module side effect goes through an integration event via the outbox.
- Architecture tests enforce this; never weaken or skip them.

### Multi-tenancy
- Every tenant-scoped table has `TenantId` (and `PropertyId` when property-scoped), RLS enabled, and a global query filter.
- Missing tenant context fails closed. Never use `IgnoreQueryFilters()` outside Platform/infrastructure code reviewed by the owner.
- SignalR groups, cache keys, file paths, background jobs and exports are tenant-scoped (see `multi-tenancy.md`).
- Every new endpoint is covered by the tenant isolation test suite automatically; do not opt endpoints out.

### Money, time and data
- Money is `decimal(19,4)` + ISO currency code, always together (`Money` value object). No `double`/`float`.
- Folio entries are append-only; corrections are reversal entries.
- Store timestamps as UTC `timestamptz`; business logic uses the property's timezone and **business date** (never `DateTime.Now`; use the clock abstraction).
- Personal data is minimised, never logged, and never sent to an AI provider without redaction.

### Messaging and idempotency
- Integration events are written to the outbox in the same transaction as the state change.
- Consumers are idempotent (inbox). Commands that create money/inventory/orders accept an `Idempotency-Key`.
- Events are versioned additively only; a breaking change means a new event name.
- Every event and log carries `TenantId`, `PropertyId`, `CorrelationId`.

### Security
- Every endpoint declares a permission; there are no "authenticated only" business endpoints.
- Resource-based checks (own tasks, amount limits) live in the feature handler, not in the UI.
- Guests use stay-bound access tokens, never staff identities.
- Demo-only endpoints must not exist in non-demo tenants (tested).

### UI
- User-facing screens never show developer or debug information: no phase or task numbers, roadmap wording ("coming in phase 2"), permission counts, ids, sequence numbers or internal codes. Empty, loading and error states speak to the hotel user in their terms.
- Colours, sizes and radii come only from the design tokens (`docs/design/design-tokens.md`); colour is never the only signal.

### Testing
- Invariants in `business-rules.md` that involve concurrency, money, tenancy or inventory must have an integration test against real PostgreSQL (Testcontainers).
- Reference the rule ID in the test name, e.g. `R1_parallel_bookings_for_last_room_only_one_succeeds`.
- In a deliberate break attempt, first verify that the build succeeded: code that does not compile can leave the old binary in place and make the test look as if it passed.

## 6. How to work on a task

1. Find the task in `docs/05-delivery/roadmap.md` and its acceptance criteria.
2. Read the relevant architecture and domain docs (section 4) and the module doc in `docs/03-modules/`.
3. Implement as a vertical slice: domain → feature (command/query, validator, handler) → endpoint → events → tests → UI.
4. Update docs in the same change: module doc, event catalog, permission matrix, business rules, and ADRs if a decision changed.
5. Check `docs/05-delivery/definition-of-done.md` before declaring the task done.
6. Summarise to the owner in Turkish: what changed, what was tested, what is open.

Unattended runs (the owner says the run is unattended): do not stop to ask, except for a decision that changes the
architecture, needs a new library or has a cost; choose the recommended option and list it under "Decisions to review"
at the end. If a background command (a CI wait, a long build) is stopped because the machine is low on memory, do not
stop and ask: switch to short foreground checks (one `gh pr checks` / `gh run view` per call) and keep going.

## 7. Conventions (summary)

Full list: `docs/05-delivery/conventions.md`.
- Feature folder per use case: `Features/<UseCase>/` containing request, validator, handler, endpoint.
- Names: commands are imperative (`CheckInGuest`), events are past tense (`StayCheckedIn`).
- Results over exceptions for expected business failures; exceptions for bugs and infrastructure failures.
- Conventional Commits (`feat(reservations): …`), small PR-sized commits.

## 8. Commands

Backend (run in `backend/`):
- `dotnet build` — build the solution (`HospitalityOS.slnx`); warnings are errors
- `dotnet test` — backend tests (xUnit v3 on Microsoft.Testing.Platform, opted in via `global.json`); integration tests start PostgreSQL with Testcontainers, so Docker must be running
- `dotnet tool restore` once, then `dotnet ef migrations add <Name> --project src/Modules/<M>/HospitalityOS.Modules.<M> --startup-project src/Modules/<M>/HospitalityOS.Modules.<M> --output-dir Infrastructure/Migrations` — new migration (make it `internal`; call `EnableTenantRowLevelSecurity` for tenant tables)

Frontend (run in `frontend/`):
- `npm ci` — install
- `npx nx run-many -t lint test build` — lint, unit test (Vitest) and build all apps
- `npx nx e2e staff-e2e` — Playwright against the compose stack at http://localhost:4200 (needs `npx playwright install chromium` once; the global setup brings the demo data up to today; `HOS_E2E_DEV_SERVER=1` uses the dev server instead)
- `npm run e2e:clean` — the whole E2E suite on a clean compose project of its own (`hospitality-os-e2e`, staff on :54200), removed afterwards; use it when the dev database has drifted (`-- --keep` leaves it running, other args go to Playwright)
- `npx nx serve staff` — dev server on :4200, proxies `/api` and `/hubs` to the API on :8080
- `npm run api:generate` — regenerate the API client after `openapi.json` changed (`HOS_UPDATE_OPENAPI=1 dotnet test --project tests/HospitalityOS.Api.Tests` in `backend/` rewrites it; CI fails when either is stale)

Stack (run in repo root; needs `.env`, copied from `.env.example`):
- `docker compose up -d --wait` — PostgreSQL, API (`:8080`), Aspire Dashboard (`:18888`), staff app behind nginx (`:4200`, task 0.12a), guest app on its own origin (`:4300`, task 3.2; guest QR links point there). DB roles are created only on an empty volume (ADR-0012): after changing role passwords, or on a database from before task 0.8 (role `hos_platform`), run `docker compose down -v` first
- Demo data: `docker compose up` runs the one-shot service `seed` (API image, `seed-demo` process mode, Development only): it loads `scripts/seed/dev-seed.sql` (tenant "Aurora Hotels", two properties, staff `reception@`, `owner@`, `frontoffice@`, `hk.supervisor@`, `housekeeper@`, `maintenance@aurora.test`, password `Aurora-Demo-2026!`, local only) and plays the template hotel's 30-day history through the real endpoints on a virtual clock; on a later day it plays the missing days. `./scripts/seed-dev.sh` (or `scripts/seed-dev.ps1`) runs it again on a running stack
- `docker compose down` — stop (`-v` also deletes the database volume)
- Production (server, published images): `deploy/compose.production.yml` with `deploy/.env`; one-shot migrations `dotnet HospitalityOS.Api.dll migrate` (service `migrator`) before the API — order in `docs/05-delivery/deployment.md`
- `dotnet run` of the API outside Docker needs `ConnectionStrings__Database` (role `hos_app`), `ConnectionStrings__Platform` (role `hos_platform`), `Auth__Jwt__SigningKey` (base64, ≥ 32 bytes) and, in Development, `ConnectionStrings__Migrations` (role `hos_migrator`; migrations run at startup) — env vars or user-secrets, see `.env.example` — and optionally `OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317` + `OTEL_EXPORTER_OTLP_HEADERS=x-otlp-api-key=<key>`

## 9. When unsure

Ask the owner. Never guess on money, tenancy, authorization, inventory, or data deletion.
