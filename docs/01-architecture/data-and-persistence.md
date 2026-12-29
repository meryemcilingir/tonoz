# Data and Persistence

## 1. Database layout

- One PostgreSQL database; **one schema per module** (`reservations`, `frontdesk`, …) plus `platform`, `identity`, `audit`, `idempotency` (the last two owned by BuildingBlocks.Infrastructure: `AuditDbContext`, `IdempotencyDbContext`, migrated before the modules).
- One EF Core `DbContext` per module, mapped to its schema; migrations per module (`dotnet ef migrations add … --context ReservationsDbContext`).
- A module never maps another module's tables. Cross-module reads go through contracts.
- Migrations run at startup in development and tests, and in other environments in the one-shot `migrate` process of the API image (`dotnet HospitalityOS.Api.dll migrate`, compose service `migrator`) before the API starts (deployment.md).
- **Roles (ADR-0012):** migrations run as `hos_migrator` (owner of schemas and tables, `ConnectionStrings:Migrations`); the application runs as `hos_app` (no superuser, no `BYPASSRLS`, owns nothing, DML only through default privileges, `ConnectionStrings:Database`); since 0.8 the outbox processor reads messages as `hos_platform` (`BYPASSRLS`, rights on outbox tables only, `ConnectionStrings:Platform`); since 1.3 it may also read the columns `tenant_id, property_id` of `reservations.room_type_inventory` (column-level grant) to list properties for scheduled per-property commands, which run as `hos_app` (ADR-0014 note).
- **Current state (task 0.6):** `Database:MigrateOnStartup` (true in `appsettings.Development.json`) migrates every module DbContext registered with `AddModuleDbContext<T>(schema)`, in registration order (module dependency order). Each module keeps its history in `<schema>.__ef_migrations_history`. `dotnet-ef` is pinned as a local tool (`backend/.config/dotnet-tools.json`, `dotnet tool restore`); each module project has a design-time factory, so `dotnet ef migrations add` needs no database (command in the module doc). Generated migrations are made `internal` and marked as generated code (`backend/.editorconfig`). A tenant-scoped table's migration calls `EnableTenantRowLevelSecurity` (multi-tenancy.md §4). **Production migration step (2.15):** the `migrate` process mode applies the pending migrations of every registered DbContext as `hos_migrator` with nothing but `ConnectionStrings:Migrations`, logs how many it applied and exits 0 (non-zero on error); a second run is a no-op (`MigrateModeTests`: real process, empty database, twice). `deploy/compose.production.yml` starts the API only after it completed successfully, and only the migrator receives the migrator credential (`ProductionComposeTests`).

- **Audit log (task 0.9):** `audit.audit_logs` is `PARTITION BY RANGE (occurred_at)` with primary key `(id, occurred_at)`,
  a default partition and monthly partitions `audit_logs_YYYY_MM` (2026-12 … 2027-12 created by the migration).
  `audit.create_monthly_partition(date)` adds a month and secures it; since task 0.11b it is `SECURITY DEFINER` and the
  maintenance service (`hos_platform`, ADR-0014) calls it hourly for the current and the next 3 months — rows of months
  without a partition would land in the default partition, which cannot be split later without moving them. Forced RLS on the parent and every partition (direct partition access uses
  the partition's own policies); `hos_app` has no `UPDATE`/`DELETE` on any of them (append-only, tested).

## 2. Conventions

| Topic | Convention |
|---|---|
| Naming | `snake_case` tables/columns (EFCore.NamingConventions) |
| Ids | `uuid` v7 (time-ordered, index-friendly), generated in the application from `IClock`; strongly typed ids in the domain (`ReservationId`); `TenantId`/`PropertyId` are shared in BuildingBlocks with EF converters in `ModuleDbContext` |
| Tenant columns | `tenant_id` (+ `property_id`) non-null, first in every index |
| Timestamps | `timestamptz`, UTC, microsecond precision (a `DateTimeOffset` round trip drops the last tick digit); `created_at`, `created_by`, `updated_at`, `updated_by` on mutable entities |
| Dates without time | `date` (stay nights, business dates, rate dates) |
| Money | `numeric(19,4)` + `char(3)` currency column; `Money` value object as an EF complex type |
| Enums | Stored as `text` (readable, safe to reorder) |
| Soft delete | Only for configuration entities (rooms, menu items) via `is_active`; never for financial or audit data |
| JSON | `jsonb` for flexible payloads (event payloads, automation DSL, audit before/after); not for queryable core data |
| Concurrency token | PostgreSQL `xmin` mapped as row version on aggregates that can be edited concurrently |

### 2.1 `Money` value object (BuildingBlocks)

- `Money.Of(amount, currency)` is the only way to create a value; properties are get-only, so `with` cannot bypass validation.
- **Currency**: three ASCII letters, normalised to upper case (`eur` → `EUR`). Whether it equals the property currency (B4) is checked by the owning feature and returned as a `Result` failure.
- **Scale and range (B4)**: at most 4 decimal places and at most 15 integer digits, i.e. what fits `numeric(19,4)`. Values outside are **rejected, never silently rounded** (`ArgumentException`).
- **Arithmetic**: `+`, `-`, unary `-`, comparisons. Mixing currencies throws `CurrencyMismatchException` — it is a bug, because foreign-currency input must have been rejected at the boundary.
- **Rounding**: only `Multiply(factor)` rounds, half away from zero to 4 places (rate × nights, percent-off). Rounding to the currency's minor unit for display or invoices is a separate, explicit step.
- **Negative amounts** are valid (reversals, refunds).
- `ToString()` is invariant (`120.5000 EUR`) and for logs/debugging only; the API serialises amounts as strings (`conventions.md` §3).

## 3. Time and business date

- `IClock` (`UtcNow`, a `DateTimeOffset` with offset zero) provides UTC now; `SystemClock` wraps the BCL `TimeProvider`. Tests and the simulator control it with their own `IClock`.
- Each property has a `TimeZoneId` (IANA). Conversions use NodaTime-free BCL `TimeZoneInfo` (no extra dependency).
- **Business date** is stored per property in FrontDesk (`frontdesk.business_days`) and changes only when night audit completes (F8). Folio entries, room charges, no-shows and KPIs use business date, not calendar date. **Current state (task 1.12, owner decisions 2026-12-13):** the first business date is the property's local calendar date; FrontDesk passes it as a parameter to every Reservations/Billing operation it starts (check-in, walk-in, extension, room move, check-out, no-shows, room charges); Reservations and Billing keep a local copy from `frontdesk.business-day-started` (the first business day FrontDesk opened) and `frontdesk.business-date-advanced` only for their own reads and HTTP features (availability, booking, inventory, manual postings), and use the calendar date only before FrontDesk has opened a business day. **Owner, 2026-12-29:** front desk operations use the business date, not the calendar date: between midnight and the night audit a walk-in or same-day booking belongs to the current business date (last night) and is priced and charged for it. A business date ahead of the calendar date cannot be audited.
- Check-in/out "times" are property policies (e.g. check-in 14:00, check-out 12:00) in property local time.

## 4. Concurrency — never double-sell

### 4.1 Room-type inventory (rule R1)
`reservations.room_type_inventory (tenant_id, property_id, room_type_id, date, physical_count, out_of_order, sold, blocked, overbooking_limit, xmin)` — one row per room type per date, pre-generated for a rolling horizon (e.g. 730 days) and extended daily.

Booking algorithm (inside one transaction):
1. Load the inventory rows for `[arrival, departure)` for the room type.
2. Check `sold + blocked + requested ≤ physical_count − out_of_order + overbooking_limit` for every night.
3. Increment `sold`; save. EF uses `xmin` as concurrency token → a concurrent writer causes `DbUpdateConcurrencyException`.
4. On conflict: reload and retry (max 3 with small jitter); then return `NoAvailability`.

Why optimistic and not `SELECT … FOR UPDATE`: contention per (room type, date) is low in a 20–150 room hotel, optimistic avoids lock waits, and the retry path is easy to test. Pessimistic locking remains an option (documented trade-off) if contention appears in load tests.

### 4.2 Physical room assignment (rule R6)
```sql
CREATE EXTENSION IF NOT EXISTS btree_gist;
ALTER TABLE reservations.room_assignments
  ADD CONSTRAINT no_overlapping_assignments
  EXCLUDE USING gist (tenant_id WITH =, room_id WITH =, period WITH &&);
```
`period` is a `daterange` `[arrival, departure)`. The domain checks first (friendly error); the constraint is the final guard that holds even under race conditions or bugs. Violations (`23P01`) are translated to a `RoomAlreadyAssigned` result.

### 4.3 Other concurrency points
| Case | Mechanism |
|---|---|
| Two receptionists editing the same reservation | `xmin` row version → 409 with "reload" UX |
| Two housekeepers picking the same task | Conditional update `WHERE status = 'Open' AND assignee_id IS NULL` |
| KDS status changes | State machine + row version |
| Night audit started twice | `BusinessDay.Status` transition `Open → Auditing` with row version; second start fails |
| Stock decrement | `UPDATE … SET qty = qty - @n WHERE qty >= @n` (atomic, no read-modify-write) |

## 5. Folio storage
- `billing.folio_entries` is insert-only: the app role has no `UPDATE`/`DELETE` grant on this table (DB-enforced append-only).
- Balance is computed `SUM(amount)` by type; a cached `balance` on `folios` is updated in the same transaction and can be recomputed.
- Unique `(tenant_id, source_type, source_id)` makes postings idempotent (B3).

## 6. Read models (Insights)
- Separate tables in `insights` schema, updated by event consumers (idempotent via inbox).
- At run time read models are fed **only by integration events** (Insights has no synchronous dependency, modules.md §3).
- Rebuildable: a **rebuild is a maintenance job, not part of run time** — started by hand by an administrator, it is an orchestrator (modules.md §2) and is the only Insights code allowed to call the source modules' query contracts; it does not replay the outbox, which is pruned. Not in v0.1: the command comes with phase 5 (roadmap); until then the dev and test seeds write the board rows themselves (owner, 2026-12-14).
- Live Room Board row per room: occupancy, cleanliness, operational, privacy, current stay summary, flags, `last_event_sequence`.

## 7. Seed and demo data
- **Current state (task 1.1):** the template hotel's structure lives in `scripts/seed/dev-seed.sql` (local development and E2E; loaded by a test against the migrated schema): Aurora Boutique Hotel with 3 floors, 42 rooms and 5 room types. Rates, inventory and reservations are added by the Reservations tasks; whether the demo template (2.9) keeps SQL or moves to per-module `SeedData` is decided there.
- **Since 2026-12-14 (owner; template data ahead of 2.9):** the structure stays SQL (`dev-seed.sql`: tenant, properties, staff, rooms, rates and inventory from 45 days back); the **operational data is created through the real API** by the `seed-demo` process mode (`HospitalityOS.Simulation`, demo-and-simulation.md §6a): ~120 reservations over ±30 days, in-house guests, folios with room charges from 30 night audits, housekeeping, OOO/OOS and the 108 conflict — the picture of design-tokens.md §6. On later days it rolls forward (the exact figures drift; the exact picture is the sandboxes' job in 2.9, which clone the template and shift its dates).
- `SeedData` per module creates the template hotel "Aurora Boutique Hotel" (fictional): 3 floors, 42 rooms, 5 room types, 3 rate plans, ~120 reservations spread over ±30 days, menus, staff for every role.
- Demo sandbox cloning (task 2.9, ADR-0018): the seed freezes each demo hotel once as a template tenant (`platform.demo_templates`); a sandbox clones it with `INSERT … SELECT` from a staging table, catalog-driven and under RLS as `hos_app`, ids remapped by a per-clone uuid prefix, dates moved by *today − template day* (also inside text/JSON). Template rows are staged once when frozen. Measured 0.8–1.0 s for both hotels (~18,000 rows).

## 8. Backup and restore (strategy)
- Dev/demo: demo data is disposable (re-seeded); template tenant is code.
- Production (v1.0): nightly `pg_dump` + WAL archiving to off-site storage; documented restore drill; per-tenant export as JSON for portability (not as backup).

## 9. Data retention (v1.0)
Per-tenant policy: guest PII anonymised N months after last stay (default 24) — in the Guests module **and in the booker snapshot of reservations** (`reservations.reservations.booker_*`, since task 1.5; erasure and retention jobs of task 6.3 must include it), ID documents deleted after legal minimum, audit logs kept per policy, processed outbox rows 7 days, demo tenants deleted at expiry. **The erasure and retention jobs of task 6.3 must cover the Ops Timeline as well** (`insights.timeline_entries`): its payload is an allow-list without guest identifiers or staff free text (insights.md §2, enforced by tests since 2026-12-14), so erasure there is a check that this still holds plus the 90-day retention — any field added to the allow-list later that can identify a guest must be anonymised by 6.3 (owner, 2026-12-14).
