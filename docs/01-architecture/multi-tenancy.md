# Multi-Tenancy and Data Isolation

Decision: shared database, shared schema, `TenantId` discriminator, with defence in depth (ADR-0002). Database roles: ADR-0012.

## 1. Tenant model

```
Tenant (organisation, billing unit)
 └── Property (hotel)  1..N
      └── operational data (rooms, reservations, stays, tasks…)
```

- **Tenant ≠ hotel.** A tenant can own several properties (small chains). Deciding this now avoids the most expensive later migration.
- Organisation-level data (users, role templates, guest profiles shared across the chain) carries `TenantId` only.
- Property-level data carries `TenantId` **and** `PropertyId`.
- Guest profiles are tenant-level so a chain recognises returning guests across its hotels.

## 2. Why shared schema

| Option | Pros | Cons | Verdict |
|---|---|---|---|
| DB per tenant | Strongest isolation, easy per-tenant restore | Migrations × N, connection pools × N, ops burden | Too heavy for one developer |
| Schema per tenant | Good isolation | Same migration problem; EF model caching issues | Too heavy |
| **Shared schema + TenantId + RLS** | One migration path, cheap tenants (demo sandboxes!), efficient | Isolation depends on discipline → mitigated by RLS + tests | **Chosen** |

Cheap tenants matter: the public demo creates one tenant per visitor (ADR-0006).

## 3. Resolving the tenant

| Caller | Source of tenant/property | Notes |
|---|---|---|
| Staff | JWT claims `tid` + active `pid` (selected property) | Property switch issues a new token after checking assignments |
| Guest | Guest access token or static room code → Tenant/Property through `TenantLocator` (`hos_platform`, three-column grant), then the stay under RLS; afterwards the guest JWT's `tid`/`pid` (ADR-0022) | Resolved server-side |
| Background job / outbox consumer | Message envelope `TenantId`/`PropertyId` | Restored into `TenantContext` before handling |
| Platform admin | No tenant by default; impersonation sets one explicitly, audited | v1.0 |
| Anonymous (landing, demo start) | None | May only hit platform endpoints |

Tenant ids in URLs/bodies are never trusted for authority; they are cross-checked against the context.

**Current state (task 0.6):** `ITenantContext` / scoped `TenantContext` (BuildingBlocks) holds `TenantId?` and
`PropertyId?` (strongly typed ids, uuid v7). `TenantContextMiddleware` (BuildingBlocks.Infrastructure, right after
`UseAuthentication()`) sets it from the `tid`/`pid` claims and adds `TenantId`/`PropertyId` to the log scope and the
request span. The context is set once per scope; a second `Set` throws. Anonymous callers, a missing `tid`, or a
malformed/empty/duplicated `tid` or `pid` (the latter logged as a warning) leave it **empty**.

The HTTP edge refuses such callers before any handler runs (`UseAuthorization()` right after `UseTenantContext()`): the
fallback authorization policy requires an authenticated user **and** a tenant context (`TenantContextRequirement`).
No or invalid credentials → **401** `auth.unauthenticated`; authenticated without a valid tenant → **403**
`tenant.context_missing`. Both are ProblemDetails with `traceId`. Only endpoints that opt out explicitly (infrastructure
probes and the sign-in endpoints, see below) skip the requirement. Code that still
reaches the database without a tenant — e.g. a job that forgot to restore the context — is a bug: `DbSession` throws
`MissingTenantContextException` before a connection is opened, answered as **500** `server.unexpected_error`. Since task 0.7 the claims come from real JWT access tokens (security-and-authorization.md §1);
integration tests sign tokens with the test host's key.

**Sign-in without a tenant (task 0.7, ADR-0013, rule T7):** requests marked `ITenantlessRequest` — only `Login`,
`RefreshSession`, `Logout` and `SelectProperty`, pinned by an architecture test — run in a unit of work **without**
`app.tenant_id` (`DbSession.BeginTenantlessAsync`), even when the caller's token has a tenant. After verifying the user,
the handler calls `DbSession.ActAsUserAsync(userId)`, which sets the transaction-local `app.user_id` once.

## 4. Isolation layers

| Layer | Mechanism | Rule |
|---|---|---|
| Application | EF Core global query filters on `TenantId` (+ `PropertyId` where applicable) | T1 |
| Database | PostgreSQL RLS policies using `current_setting('app.tenant_id')`; app role is not table owner, `FORCE ROW LEVEL SECURITY` | T2 |
| Connection | `set_config('app.tenant_id', @tenant, true)` (= `SET LOCAL`) right after `BEGIN`, by the unit of work (`DbSession`) and by an EF Core transaction interceptor; commands outside a transaction are rejected | T2 |
| Database roles | Application role `hos_app` is `NOSUPERUSER NOBYPASSRLS` and owns nothing (DML only); `hos_migrator` owns the tables; the superuser is used only to bootstrap (ADR-0012) | T2 |
| Realtime | Group names built server-side from claims: `t:{tid}:p:{pid}:d:{dept}`, `t:{tid}:p:{pid}:stay:{id}` | T3 |
| Background jobs | Every job/message carries tenant; a missing tenant on a tenant-scoped job fails | T4 |
| Cache | Key prefix `t:{tid}:` mandatory via a cache wrapper; raw `IMemoryCache` not injected into modules | T5 |
| Files | Paths `tenants/{tid}/properties/{pid}/…` via `IFileStorage` (task 3.10: `FileKey` is built from typed ids only and refuses `..`; writes need the key's tenant to be the current one); downloads only through signed URLs (`GET /api/files`, HMAC over key + expiry, 10 minutes, ADR-0029) | T5 |
| Exports/reports | Generated inside a tenant context; files stored under the tenant prefix | T5 |
| Logs/traces | `TenantId`, `PropertyId` on every log scope and span | — |
| Demo endpoints | Only on `IsDemo` tenants; absent from production configuration | T6 |

### Why `SET LOCAL` and not `SET`
Npgsql pools connections. `SET` would leak a tenant id to the next request that reuses the connection. `SET LOCAL` is scoped to the current transaction and disappears at commit/rollback. Therefore every tenant-scoped DB access runs inside a transaction (the dispatcher's transaction behaviour for commands; a read-only transaction for queries).

Npgsql's reset on return to the pool (`DISCARD ALL`) would also clear a session-level `SET`, but it is not relied on:
it does not help behind a transaction-pooling proxy or for several units of work on one connection. The pool test
switches it off and proves `SET LOCAL` alone does not leak; a companion test proves a session-level `SET` would.

### Unit of work (task 0.6)
- `DbSession` (scoped, BuildingBlocks.Infrastructure) owns one `hos_app` connection per scope and at most one transaction.
  `BeginAsync(ReadWrite | ReadOnly)` checks the tenant context first (fail closed), opens the connection, sends `BEGIN`,
  then `SET TRANSACTION READ ONLY` (queries) and `set_config('app.tenant_id', …, true)` in one round trip.
- Every module DbContext is registered with `AddModuleDbContext<T>(schema)`: it uses the scope's connection and is
  **enlisted** in the active transaction, whether it was resolved before or after `BEGIN`. This is the shared
  connection/transaction ADR-0016's atomic stay operations need. Nested units of work in one scope are rejected.
- Dispatcher pipeline: logging → validation → **transaction** → handler. `CommandTransactionBehavior` commits only a
  successful `Result`; a failure `Result` or an exception rolls back. `QueryTransactionBehavior` runs queries read-only.
- `TenantTransactionInterceptor` (EF Core) applies the same `SET LOCAL` when a module DbContext starts its own transaction
  outside the dispatcher (seeding, jobs); module DbContexts use `AutoTransactionBehavior.Always`, so even a single-row
  `SaveChanges` gets one. `TransactionRequiredInterceptor` rejects any module DbContext command without a transaction.
- `ITenantlessRequest` (ADR-0013): the same behaviours open the unit of work with `BeginTenantlessAsync` (no
  `app.tenant_id`; read-only for queries); `ActAsUserAsync` is rejected outside it, and twice within it. Every other
  request still requires a tenant.

### Tenant-less tables and user-owned rows (ADR-0013)
- **Global tables** (no `tenant_id`, no RLS, one module only): `identity.users`, `identity.sessions`,
  `identity.refresh_tokens`. A database test classifies every table as tenant-scoped (forced RLS) or listed as
  tenant-less; an unlisted global table fails it.
- **User-owned tenant tables** `identity.memberships`, `identity.role_assignments`: `tenant_isolation` as usual plus
  `own_rows_read` (`FOR SELECT USING (user_id = NULLIF(current_setting('app.user_id', true), '')::uuid)`), added by the
  migration helper `EnableOwnRowsRead`. Reads see `tenant OR own user`; writes still need the tenant. `app.user_id` is
  never set in tenant units of work.

### RLS policy shape
```sql
ALTER TABLE reservations.reservations ENABLE ROW LEVEL SECURITY;
ALTER TABLE reservations.reservations FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_isolation ON reservations.reservations
  USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
  WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
```
`current_setting(..., true)` returns NULL when the setting was never defined on the connection and `''` once a
transaction-local value has ended on it; `NULLIF` turns both into NULL → the predicate is never true → zero rows (fail
closed), and no `invalid input syntax for type uuid` error on a reused pooled connection.

Migrations call `migrationBuilder.EnableTenantRowLevelSecurity("table", "schema")` (BuildingBlocks.Infrastructure),
which emits the three statements above; `tenantColumn: "id"` covers the tenant registry `platform.tenants`, which is
keyed by the tenant id itself.

Platform-level jobs (sandbox cleanup, outbox polling across tenants) use a separate DB role with `BYPASSRLS` (`hos_platform`, created with the outbox in task 0.8, ADR-0012), used only by Platform infrastructure code. The outbox processor reads messages with this role but **handles** each message under the message's tenant context with the normal role.

**Current state (task 0.8):** `hos_platform` is created by the init script (`NOSUPERUSER BYPASSRLS`, no ownership, no
default privileges, `CONNECT` only); `CreateOutbox(schema)` grants it `USAGE` on the schema and `SELECT, UPDATE` on that
outbox table — nothing else (tested: no access to platform, identity, audit or idempotency tables, no DDL). Its
connection string `ConnectionStrings:Platform` is used only by the outbox processor, the failed-events administration,
the outbox health check and, since 0.11b, the maintenance service (ADR-0014: `DELETE` on outbox tables, `SELECT,
DELETE` on idempotency records, `EXECUTE` on the audit partition function — still no DDL and no business tables).

## 5. Property-level authorization within a tenant

Tenant isolation answers "which organisation"; property scope answers "which hotel inside it".
- Role assignments are scoped to the organisation or to a specific property (see `security-and-authorization.md`).
- The active property is a claim; endpoints for property data require the caller to hold a role assignment covering that property.
- Global query filters include `PropertyId` for property-scoped entities; RLS enforces tenant only (property checks are an application concern because one user may legitimately switch property).

## 6. Indexing

- Every index on tenant-scoped tables starts with `tenant_id` (and `property_id` when relevant): `(tenant_id, property_id, date)`.
- Unique constraints include `tenant_id`: e.g. `UNIQUE (tenant_id, property_id, number)` for rooms.

## 7. Verification

- **Tenant isolation test suite** (CI, mandatory): seeds tenants A and B; enumerates all endpoints from the endpoint data source; calls each with A's credentials using B's resource ids; expects 404/403 and no B data in any response.
- **RLS test**: raw SQL as the app role without `app.tenant_id` returns zero rows for every tenant-scoped table.
- **Migration test**: every table with `tenant_id` has RLS enabled and forced.
- **Role test**: the app role is no superuser, has no `BYPASSRLS`, owns nothing, cannot disable/drop policies or `SET ROLE`.
- **Definer function test** (ADR-0014): every `SECURITY DEFINER` function in the database — including future ones — has
  a fixed `search_path` without `$user`/`public` and with `pg_temp` last, and no `EXECUTE` for `PUBLIC`
  (`SecurityDefinerFunctionTests`, with a companion test proving the check fails).
- **Pool test**: a pooled connection carries no tenant into the next request.

**Current state (task 0.6):** `backend/tests/HospitalityOS.TenantIsolationTests` (Testcontainers PostgreSQL created with
the production role script) covers the RLS, migration, role and pool tests, the unit of work, and claims → context →
RLS through HTTP; the migration and pool tests each have a companion test proving they can fail. The EF Core filters
(T1) are tested on their own in `HospitalityOS.Modules.Platform.Tests` over a superuser connection, so RLS cannot hide a
missing filter.

**Endpoint suite (task 0.10):** `HospitalityOS.TenantIsolationTests/Endpoints`. Seeds tenant A (a user holding every
tenant role at organisation scope, so authorization never stops a request before the isolation logic) and tenant B
(a staff user). For **every** route endpoint of the API's `EndpointDataSource` and each of its HTTP methods it signs in
as A through the real session endpoints (login + property selection), then calls the endpoint with A's access token,
refresh cookie and a fresh `Idempotency-Key`, putting B's ids into route parameters (by name, or `{id}` by the resource
segment before it — `IsolationSeed.ForeignId`) and into id-like body properties of the endpoint's request type
(`*TenantId`, `*PropertyId`, `*UserId`). Violations: any 5xx; any of B's markers (tenant, property and user id, e-mail)
in the response; B's id in the route not answered 403/404; B's ids in the body answered 2xx; any change of B's rows
(checksum over every tenant table, B's tenant row, user and sessions, read as the superuser before and after each
call). A route parameter without a known resource of B fails the suite, so a new endpoint cannot slip through
untested — extend `IsolationSeed` with the new resource instead. A companion test proves the suite reports an endpoint
that echoes B's id, one that writes to B past RLS, and one with an unknown route parameter. The suite writes
`tenant-isolation-report.md` (endpoint count per category, status per endpoint), which CI shows on the run summary.

**A check counts only when the request got in (owner, 2026-12-26).** A refusal that came from a gate in front of the
handler proves nothing about isolation, so it fails the check: 400 (binding or validation), 401, 405, 406, 411, 413,
415, 429, a 403/404 without an application error `code` (framework answers) and the gates `auth.unauthenticated`,
`auth.permission_denied`, `tenant.context_missing`. A check passes on a success or on a refusal the application itself
gave (ProblemDetails `code` on 403, 404, 409, 422) — the only exception is a `platform.*` endpoint, which no tenant user
may call by design: its `auth.permission_denied` is the check. To get in, the suite fills required and simple optional
query parameters (B's ids in required id parameters, counted with the body references), speaks the SignalR protocol on
hubs (POST negotiate; the connection endpoint with a negotiated connection: the first long-polling GET and the handshake
POST), signs in with A's real credentials and exchanges A's real guest token, and uses values validators accept (e-mail,
phone, language, time zone, role code, and per request type the enum names carried as text). A violation from a 400
names the rejected fields. Introducing the rule found **21 checks that had been passing for the wrong reason**: 13
answered 400 (validation or missing query parameters: availability, reservations list and create, walk-in, invitations,
password-reset confirmation, property settings, outlets, staff and guest requests, category policies, guest consents,
guest privacy), 2 answered 401 (sign-in and guest exchange with made-up credentials) and 6 SignalR checks answered 400
or 405 (both hubs called without a connection, and a GET on negotiate, which is POST only — those two checks are gone,
so the suite has 169 checks instead of 171). The other 19 now reach the handler; the companion test proves a 400 and a
code-less 404 are reported.
- **Realtime test**: a client of tenant A never receives a message published for tenant B (task 0.11,
  `RealtimeTests`; the hub endpoints are also part of the endpoint suite).
- **Cache/file tests**: wrappers reject keys/paths without tenant prefix.

## 8. Tenant lifecycle

| Operation | Release | Notes |
|---|---|---|
| Create tenant + first property + owner | v0.1 (seed), v1.0 (self-service onboarding) | |
| Demo sandbox clone/expire | v0.1 | ADR-0006 |
| Suspend tenant | v1.0 | Blocks logins, keeps data |
| Export tenant data | v1.0 | GDPR/portability |
| Delete tenant | v1.0 | Hard delete after retention period; audited |
