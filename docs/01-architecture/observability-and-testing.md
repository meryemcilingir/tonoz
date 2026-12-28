# Observability and Testing

## 1. Logging
- Serilog, structured JSON, enriched with `TenantId`, `PropertyId`, `UserId` (hashed for guests), `CorrelationId`, `Module`.
- No PII in logs: request bodies are not logged; destructuring policies mask known sensitive properties.
- Levels: `Information` for business milestones (check-in done), `Warning` for expected failures worth attention (concurrency retries exhausted), `Error` for bugs/infrastructure.
- **Current state (task 0.4b):** Serilog writes compact JSON (`RenderedCompactJsonFormatter`) to stdout and forwards every event to the OpenTelemetry logger provider (`writeToProviders`), so OTLP log export is unchanged. Levels come from the `Serilog` section of appsettings (`HospitalityOS` at `Debug` in Development). One summary event per HTTP request (`UseSerilogRequestLogging`; `/health/*` at `Verbose`, 5xx at `Error`). `CorrelationId` is in the log scope from the first middleware; the dispatcher adds `Module` and `RequestName`. Business failures are logged at `Information` with `ErrorCode`; exceptions are logged once by the host, not by the dispatcher. Since 0.6 `TenantId` and `PropertyId` are in the log scope (and span tags `hospitalityos.tenant_id`/`property_id`) for requests with a tenant; since 0.7 `UserId` (from `sub`) too, also for requests without a tenant, and the span tag `hospitalityos.user_id`. EF Core logs at `Warning` (no SQL in the log by default).

## 2. Tracing and metrics
- OpenTelemetry for ASP.NET Core, HttpClient, Npgsql, plus custom spans for dispatcher, outbox processing and AI calls.
- Custom metrics: `outbox_pending`, `outbox_failed`, `outbox_latency_ms`, `booking_conflict_retries`, `signalr_connections`, `ai_tokens_used`, `sandbox_active`.
- Dev UI: .NET Aspire Dashboard as a standalone container (decided, Q8).
- Health checks: `/health/live` (process only, no dependency checks) and `/health/ready` (DB `SELECT 1`; outbox lag threshold from task 0.8). Both are anonymous infrastructure probes: no tenant context, no permission, excluded from the tenant isolation suite. Probe requests are not traced.
- OTLP export (traces, metrics, logs) is enabled when `OTEL_EXPORTER_OTLP_ENDPOINT` is set; Docker Compose points it at the Aspire Dashboard with an API key.

## 3. Test strategy

| Level | Tool | Scope | Runs |
|---|---|---|---|
| Unit | xUnit | Domain aggregates, value objects, condition evaluator, pricing, priority scoring | Every commit |
| Architecture | NetArchTest | Module references, layering, naming, visibility | Every commit |
| Integration | xUnit + Testcontainers (PostgreSQL) + `WebApplicationFactory` | Feature slices end-to-end through HTTP, RLS, constraints, outbox, inbox, idempotency | Every commit |
| Tenant isolation | Custom suite (integration) | Every endpoint × cross-tenant ids | Every commit |
| Concurrency | Integration with parallel tasks | R1, R6, task claiming, stock decrement, night audit double start | Every commit |
| Realtime | `HubConnection` clients in tests | Group isolation, resync | Every commit |
| Frontend unit | Vitest via Angular's unit-test builder (Q15) | Stores, pure logic, critical components | Every commit |
| E2E | Playwright | Key user flows across apps; demo presets | PR + nightly |
| Accessibility | axe-core via `@axe-core/playwright` (Q17) | Every staff screen × light/dark × 1440/360 px; impact serious or critical fails | Every commit (E2E workflow) |
| Simulation | Simulator scenarios in CI | Cross-module flows under virtual time | Nightly |
| Load (optional) | k6 (free, OSS) | Availability search, booking contention | Before releases |

Principles:
- Prefer integration tests through HTTP for features; unit tests for complex domain logic.
- **No in-memory database provider** — RLS, `EXCLUDE` constraints and `SKIP LOCKED` only exist in PostgreSQL.
- Tests named after rule IDs where applicable (`R6_overlapping_assignment_rejected_by_database`).
- One Testcontainers PostgreSQL per test run, database per test class, Respawn-style reset (or transactions) for speed.
- **Messaging (task 0.8):** `HospitalityOS.BuildingBlocks.IntegrationTests/Messaging` drives the processor by hand
  (`Messaging:Outbox:Enabled=false`, fake clock, small batches) on a probe module schema `messaging_probe` with outbox,
  inbox and flaky/chained consumers, covering every row of the failure table above plus E1, E4, T4 and the replay
  endpoint; a second host with the background processor and a one-minute poll proves the NOTIFY wake-up. Both run in
  one xUnit collection because they share the probe outbox.
- **Current state (task 0.6):** `HospitalityOS.IntegrationTests.Shared` provides `PostgresFixture` (xUnit v3 assembly fixture: one `postgres:18-alpine` container per test assembly, roles from `deploy/postgres/init/01-roles.sh`, migrated once through the real startup path as `hos_migrator`), `ApiFactory` (`WebApplicationFactory<Program>`, environment `Testing`, connected as `hos_app`), real JWT validation with a random signing key per host, `TestTokens` (tokens with chosen claims signed with that key,
also malformed ones), `TestEndpoints` (test-only endpoints matched in front of the host pipeline, so they pass
authentication, tenant context and authorization with their own metadata), tenant/user seeds (`TenantSeed`,
`IdentitySeed`) and raw SQL helpers per role. Tests share one database per run and isolate their data by seeding tenants with fresh ids; a database per test class follows when a suite needs exclusive state (e.g. the endpoint isolation suite, task 0.10). Rule-verification tests prove the migration and pool tests can fail. Since 0.10 the endpoint isolation suite
(`multi-tenancy.md` §7) runs on the shared database: it creates fresh tenants A and B and compares checksums of B's rows
only, so it needs no exclusive state.

**Time in tests (owner, 2026-12-24).** A test result never depends on the day it runs. Backend tests run on the run's
`TestClock` (`HospitalityOS.Testing`): a fixed start (Wednesday 12 June 2030, 07:00 UTC; `HOS_TEST_NOW` moves it) that
runs at real speed. `ApiFactory` registers it as the API's `IClock` and validates both JWT schemes' lifetimes against the
host's final clock, so a test's own `FakeClock` (started at `TestClock.Now`) still works. Seeds and test SQL write
`@now` (bound to the run's clock by `RunClockSql`) and pass dates explicitly, never `now()` or `current_date`; timeouts
use a `Stopwatch`; the demo seed's "real time" is the run's clock. `TestClockGuardTests` fails on any read of the
machine's clock in `backend/tests` (and on `new Date()` in the E2E projects, which take today from the API's business
date). Frontend unit tests only use offsets from `Date.now()` (expiry in 15 minutes) and assert no calendar day.
`.github/workflows/backend-dates.yml` (nightly, by hand, and on pull requests touching tests or time code)
runs the whole backend suite three times with the runner's system clock moved (`date -s`, NTP off — the test process,
Docker and PostgreSQL alike) and the run's clock started on the same instant: the coming month end (22:30 UTC, already
the 1st in Istanbul), 31 December (21:30 UTC, already 1 January in Istanbul) and the next EU daylight-saving change
(00:30 UTC, London changes during the run). Builds and image pulls happen on the real date; the clock goes back after
the tests. (libfaketime was tried first: the .NET host build hangs under it.)

**Database connections in tests (owner, 2026-12-25).** Every test assembly has its own container, and any test class
may start its own API host next to the shared one, so slot use is "hosts alive at once × their pools" plus the test
code's own pools. `PostgresFixture` bounds every connection string it hands out (`hos_app` 50, `hos_platform` 20,
`hos_migrator` 10, superuser 20; idle connections close after 10 s) and checks for leaks: after the shared host is
disposed and every pool cleared, the server must be back at the connection count it had before the first host started,
or the run fails and lists the connections left open. Peak and after-run counts per assembly go to the CI summary
("Test database connections"). The check found one leak when it was introduced: `PlatformDataSource` was registered as a
ready instance, which the DI container never disposes, so every disposed host left its `hos_platform` pool open; it is
now registered through a factory. With the leak fixed the container keeps PostgreSQL's default `max_connections` (100).

### Known flaky tests

Tests that failed without a code change. An entry stays until its cause is fixed and the fix has a reason, not until it
stops failing. Status: *open* (cause unknown or not fixed), *mitigated* (made rarer, cause understood), *fixed*.

| Test | Symptom | First seen | Status |
|---|---|---|---|
| `Eventually`-based waits (outbox consumers, background services, e.g. `MaintenanceTests`) | Times out at the 20 s default when the backend suite runs on a loaded machine (frontend build or Playwright at the same time, memory pressure); passes alone | 2026-12-14 | mitigated — run the backend suite alone locally, heavy suites in CI |
| `RequestTests.S2_completing_the_task_completes_the_request…` (GuestServices) | `withinSla` false on some runs: a test host on a clock days ahead processed other tests' outbox events and stamped the completion late | 2026-12-25 | fixed — hosts on their own clock run with `Messaging:Outbox:Enabled=false`; the run-clock host consumes |
| Integration tests across assemblies (500 responses) | `53300 remaining connection slots are reserved` on a slow runner during the year-end date run | 2026-12-24 | fixed — `PlatformDataSource` leak (above), bounded pools, leak check after every run |
| `CheckOutTests` (FrontDesk) — any test using `InHouseAsync`: `F7_early_check_out_…` (2026-12-25), `ADR0016_check_out_failing_in_FrontDesk_leaves_the_folio_open` (2026-12-26, main); `GuestAccessTests.Break_guest_and_staff_tokens_never_cross_surfaces` (2026-12-26, push run of #100, same `InHouseAsync` arrange step); `GuestAccessTests.G1_expired_token_is_refused` (2026-12-26, #102, "folio not opened within 60 s") | `KeyNotFoundException` reading `id` from the check-in response in the arrange step: check-in answered without a stay body (after ~22 s, a loaded runner); the check-out under test never ran. Passed on rerun. The arrange step now asserts the status and prints the answer, so the next occurrence names its cause | 2026-12-25 | fixed — the cause was the folio wait, not the check-in: `Eventually` returns the last answer after 20 s, and Billing (opening the folio from the check-in event) had not answered yet on a loaded runner, so the 404's body had no `id`. The arrange steps now wait 60 s and assert the folio was found. **Fixed 2026-12-26** (G1 failed again at 60 s, owner asked for the root cause): a short-lived test host (outbox on by default) was disposed while it held the check-in event — the server log shows "Application is shutting down" 60 ms after G1's check-in. The stopping processor left the event claimed until its 1-minute lease ended, so no other processor could take it; the shared host reclaimed it only after the lease plus a poll. Product cause, also on every deploy: a stopping processor now hands back its unfinished claims at once (`OutboxShutdownTests`). The fake-clock host of `Break_brute_force_on_the_surname…` no longer processes the shared outbox. The arrange steps wait 30 s and, on failure, print `OutboxDiagnostics` (the event's outbox row and inbox entries, each outbox's backlog and lag, LISTEN connections, notification queue) |
| E2E `guest-requests-live.spec.ts` (and any test on `ownRooms`) | `room.number` undefined: the own rooms were taken from the board as soon as they were clean and vacant, while a dimension event can open a board row before the room's own event names it | 2026-12-26 | fixed — `createOwnRooms` also waits for the room number |
| `EarlyCheckInTests.Early_check_in_bonus_appears_…` (priority 110 instead of 140) and `HandoverTests.Handover_lists_what_is_still_open…` (5 items instead of 4) | Failed on #100's month-end/year-end runs and on #101's CI (2026-12-26): each test asserted after waiting for only part of what it checks — the early check-in bonus but not the arrival bonus (another module's event), a count of open items that is also true between an order's "placed" and "delivered". More consumers (the v0.2 timeline) widened the window | 2026-12-26 | fixed — they now wait for both bonuses, and for every published event to be delivered |
| E2E `f7-request-sla-escalation.spec.ts` (F-7) | The maintenance queue did not show the guest's request in English (`request-translation`) within 30 s, once, during the v0.4 release work (#128); green on the rerun. The translation runs in a 5-second property job with a simulated provider, so a slow runner or a queued job is the likely cause, not confirmed: the API's log was not kept then | 2026-12-28 | open — failed runs now keep the API server's log (`api-server-log` artifact), so the next occurrence can be read |
| E2E tests that take `ownRooms` or book for the business date (42 failures in rounds 3–5 of #130's shuffled run, 2026-12-28) | "the own room type is bookable" times out: the run crossed midnight in the hotel's time zone (21:00 UTC). Reservations checks an arrival against the property's **calendar** date (29 Dec), the fixture books for the **business** date (still 28 Dec until the night audit), so availability answers "arrival in the past". Unrelated to the change under test; a run started after midnight is green (the global setup brings the hotel up to today) | 2026-12-28 | open — the fixture could take the later of the two dates; whether the front desk should book for the business date between midnight and the night audit (late walk-ins) is a product question for the owner |

## 4. CI (GitHub Actions)

```
on: push / pull_request
jobs:
  backend:  restore → build (warnings as errors) → unit + architecture → integration (Testcontainers)
  frontend: nx affected -t lint test build
  e2e:      docker compose up → playwright (PR: smoke; nightly: full + simulation)
  security: dependency vulnerability scan
```
Badges in README: build, tests, tenant isolation (endpoint count), coverage (informational, no gate).

**Current state (task 0.3):** `.github/workflows/ci.yml` runs on every push and pull request with two jobs — `backend` (restore → `dotnet format --verify-no-changes` → build `Release`, warnings as errors → `dotnet test`) and `frontend` (`npm ci` → `nx format:check --all` → `nx run-many -t lint test build`). Fix formatting locally with `dotnet format` (in `backend/`) and `npx nx format:write` (in `frontend/`). NuGet and npm caches are used; a newer run on the same branch/PR cancels the older one (`concurrency`). The README shows the CI badge. Since task 0.5 `dotnet test` also runs the architecture tests (`HospitalityOS.ArchitectureTests`); shared test helpers live in `HospitalityOS.Testing`. Since 0.6 `dotnet test` also runs the Testcontainers integration tests (`HospitalityOS.TenantIsolationTests`, `Modules/HospitalityOS.Modules.Platform.Tests`); they need Docker, which GitHub's Ubuntu runners provide. Since 0.12a: `HospitalityOS.Api.Tests` (`ApiContractTests`) fails when the committed `frontend/libs/shared/api-client/openapi.json` differs from the document the endpoints describe (update with `HOS_UPDATE_OPENAPI=1`); the frontend job regenerates the client and fails on a diff; `.github/workflows/e2e.yml` builds and starts the compose stack with throw-away secrets, loads `scripts/seed/dev-seed.sql` and runs Playwright (`staff-e2e`, Chromium) against the staff container, uploading the report and the stack logs on failure. Frontend libs have unit tests (Vitest via Angular's unit-test builder, see `frontend-architecture.md` §2). Since 3.4 (housekeeping, 2026-12-26) the backend job writes the README test-count badge from the test run summary (`backend-tests.json`, shields.io endpoint format); on a push to main the `badges` job publishes it on the orphan branch `badges` (its only write permission). Since the owner's v0.4 review (2026-12-28) a failed backend or E2E run keeps the API server's log as the artifact **api-server-log**: the backend test hosts write it through `ServerLogFile` (an extra Serilog sink, only when `HOS_TEST_SERVER_LOG_DIR` is set — their stdout is not kept by the test platform; one JSON line per event with the host's number, one file per test assembly; every run prints its size on the summary), the E2E workflows save `docker compose logs` of the API and of the whole stack. Still to come: `nx affected` instead of `run-many` once the workspace grows and the dependency vulnerability scan.

**Performance budgets (owner, 2026-12-24).** A budget that needs a quiet runner is checked in
`.github/workflows/perf.yml` (nightly and by hand), not on every pull request: the demo sandbox clone (ADR-0006) must
take under 2 s, the median of five after a warm-up, with every timing in the run's summary (`HOS_PERF_BUDGETS=1`). The
regular test run keeps the same measurement with a loose 5 s sanity limit, which still catches a clone that went wrong.

**E2E test data.** The staff E2E suite runs against one compose stack and its seeded template hotel, which is busy by
design. A test never takes "a free room" from it, because what is free would depend on the tests that ran before. A test
that needs rooms asks the fixture `ownRooms(count)` (`frontend/apps/staff-e2e/src/support/fixtures.ts`): a room type of
its own with BAR prices and new rooms, created through the API as the owner and deactivated again when the test ends. A
test that changes the whole hotel (the night audit moves the business date) gets the fixture `sandbox`, a demo sandbox
(a fresh copy of the template hotel on today's date), deleted afterwards. Other tests only read the shared hotel or
create guests with unique names. `.github/workflows/e2e-shuffled.yml` (`frontend/tools/e2e/run-shuffled.mjs`) proves it:
five rounds, each a new random order of every test, one test per Playwright run, no retries; it runs when the suite
changes and by hand (rounds, seed to replay an order).

## 5. Quality gates
- Build warnings are errors (nullable enabled).
- Architecture and tenant isolation suites must pass; they are never skipped.
- Formatting: `dotnet format` and Prettier/ESLint checks in CI.
