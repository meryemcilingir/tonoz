# Multi-tenant isolation in depth: EF Core filters, PostgreSQL RLS, and the tests that prove it

*Draft for dev.to and LinkedIn. Code is quoted from the repository at tag v0.1.1.*

The worst bug a hotel management system can ship is not a crash. It is a receptionist at one hotel opening the
reservation list and seeing another hotel's guests: names, phone numbers, room numbers, what they paid. Nothing
throws, nothing turns red in the logs, and you find out from a customer.

I am building Tonoz, a hotel operations system for independent and boutique hotels, as a single developer. Every
hotel group is a tenant in the same PostgreSQL database. A small chain is one tenant with several properties; the public demo creates a fresh tenant for
every visitor. That last point is why I chose a shared schema with a `tenant_id` column instead of a database or schema
per tenant: tenants have to be cheap enough to create by the hundred and throw away after three hours.

A shared schema puts the whole isolation promise on discipline. This post is about how I took discipline out of the
equation: four layers that each fail closed on their own, and a test suite that checks the layers instead of trusting
them.

## The threat model in one sentence

Any code path that reaches the database without the right tenant must see nothing, write nothing, and fail loudly
enough that I notice. "Any code path" includes the ones I have not written yet, which is the hard part.

## Layer 1: EF Core global query filters

The first layer is the one most .NET teams already have. Every module has its own `DbContext`, derived from a base
class that exposes the tenant of the current request scope, and every tenant-scoped entity gets a filter such as
`HasQueryFilter(folio => folio.TenantId == CurrentTenantId)`
([BillingDbContext.cs](https://github.com/meryemcilingir/tonoz/blob/v0.1.1/backend/src/Modules/Billing/HospitalityOS.Modules.Billing/Infrastructure/BillingDbContext.cs#L26)).
EF Core evaluates `CurrentTenantId` per query. When it is null, the comparison against `NULL` matches no row, so a
forgotten tenant context returns an empty list rather than everything.

Filters are not enough. They protect only queries that go through EF Core, only on entities that declare them, and
anyone can call `IgnoreQueryFilters()`. Raw SQL or a new entity without a filter bypasses the layer completely. So this
layer is where property-level scoping lives, not the security boundary.

## Layer 2: row-level security, forced

The boundary is in PostgreSQL. Every table with a `tenant_id` gets a policy that compares the row's tenant with a
transaction-local setting. Migrations do not write that SQL by hand; they call one helper:

```csharp
var qualified = Qualify(schema, table);
var predicate = $"{Quote(tenantColumn)} = NULLIF(current_setting('{TenantSessionVariable.Name}', true), '')::uuid";

migrationBuilder.Sql($"ALTER TABLE {qualified} ENABLE ROW LEVEL SECURITY;");
migrationBuilder.Sql($"ALTER TABLE {qualified} FORCE ROW LEVEL SECURITY;");
migrationBuilder.Sql($"CREATE POLICY {PolicyName} ON {qualified} USING ({predicate}) WITH CHECK ({predicate});");
```

([RowLevelSecurityMigrationExtensions.cs](https://github.com/meryemcilingir/tonoz/blob/v0.1.1/backend/src/BuildingBlocks/HospitalityOS.BuildingBlocks.Infrastructure/Persistence/RowLevelSecurityMigrationExtensions.cs#L40-L45))

Three details in those lines carry most of the weight.

`FORCE ROW LEVEL SECURITY` makes the policy apply to the table owner as well. Without it, PostgreSQL exempts the owner,
and an application that connects as the owner sees every row.

`WITH CHECK` applies the same predicate to writes. Without it, a caller could insert a row into another tenant or
update its own row's `tenant_id` to someone else's.

`NULLIF(..., '')` is there because of a bug the tests found. `current_setting('app.tenant_id', true)` returns `NULL`
when the setting was never defined on the connection, but an empty string once a transaction-local value has ended on
it. On a reused pooled connection the plain `::uuid` cast failed with `invalid input syntax for type uuid`. With
`NULLIF`, both cases become `NULL`, the predicate is never true, and the query returns zero rows.

## Layer 3: a database role that cannot get around it

RLS is only as strong as the role it applies to. A superuser, or any role with `BYPASSRLS`, ignores every policy. So
the database has three roles, created once on an empty data directory:

```sql
CREATE ROLE hos_migrator LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
  PASSWORD :'migrator_password';
CREATE ROLE hos_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
  PASSWORD :'app_password';
-- BYPASSRLS needs a superuser to grant, so this role is created here; its table rights come from migrations.
CREATE ROLE hos_platform LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION BYPASSRLS
  PASSWORD :'platform_password';
```

([deploy/postgres/init/01-roles.sh](https://github.com/meryemcilingir/tonoz/blob/v0.1.1/deploy/postgres/init/01-roles.sh#L27-L33))

`hos_migrator` owns the schemas and tables and runs migrations; it never serves a request. `hos_app` is what every
request and every background job connects as. It owns nothing and gets only `SELECT, INSERT, UPDATE, DELETE` through
default privileges, so it cannot drop a policy, disable RLS, truncate a table, or `SET ROLE` to the owner. Even
`SET row_security = off` does not help it: for a role without `BYPASSRLS` the query fails instead of returning rows.

`hos_platform` is the one role that bypasses RLS, and that is exactly why it is so narrow. The outbox processor uses it
to find pending messages across tenants, but it *handles* each message as `hos_app` under the message's tenant. Its
grants are `SELECT, UPDATE` on the outbox tables and a few maintenance rights, and the tests check that list is exact.

## Layer 4: tenant context per transaction, never per connection

The policy reads `app.tenant_id`. The question is how that value gets onto the connection without ever leaking to the
next request that borrows the same pooled connection. The answer is `SET LOCAL`, written as
`SELECT set_config('app.tenant_id', @tenant_id, true)` so the tenant id is a bind parameter instead of concatenated SQL
([TenantSessionVariable.cs](https://github.com/meryemcilingir/tonoz/blob/v0.1.1/backend/src/BuildingBlocks/HospitalityOS.BuildingBlocks.Infrastructure/Persistence/TenantSessionVariable.cs#L17-L22)).

A transaction-local setting disappears at commit or rollback, so the consequence is a rule: every database access runs
inside a transaction. The unit of work opens one per command (and a read-only one per query) and sets the tenant right
after `BEGIN`. Before it opens a connection at all, it asks the tenant context for a tenant and throws if there is none.
An EF Core interceptor rejects any command that arrives without a transaction, and module contexts are configured to
open one even for a single-row `SaveChanges`.

Npgsql's reset on return to the pool would also clear a session-level `SET`, but I do not rely on it: it does not hold
behind a transaction-pooling proxy.

## SECURITY DEFINER, the hole you dig yourself

Sooner or later something legitimate needs to cross tenants. For me it was sign-in: a user who works for two hotel
groups needs to see both names in the property picker before choosing one. The textbook tool is a `SECURITY DEFINER`
function, which runs with its owner's rights. Because RLS is forced, even the owner is filtered, so the function does
not bypass the policy. It enters each requested tenant's context in turn and lets the policy decide:

```sql
CREATE FUNCTION platform.directory_names(tenant_ids uuid[], all_properties_of uuid[], property_ids uuid[])
RETURNS TABLE (kind text, id uuid, tenant_id uuid, name text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    requested uuid;
BEGIN
    IF NULLIF(current_setting('app.user_id', true), '') IS NULL
       OR NULLIF(current_setting('app.tenant_id', true), '') IS NOT NULL THEN
        RETURN;
    END IF;

    FOR requested IN SELECT DISTINCT t FROM unnest(tenant_ids) AS t WHERE t IS NOT NULL LOOP
        PERFORM set_config('app.tenant_id', requested::text, true);
```

([20261212190522_TenantDirectory.cs](https://github.com/meryemcilingir/tonoz/blob/v0.1.1/backend/src/Modules/Platform/HospitalityOS.Modules.Platform/Infrastructure/Migrations/20261212190522_TenantDirectory.cs#L23-L36))

It answers only inside a verified sign-in, returns ids and names only, and only `hos_app`
may execute it. The `search_path` line matters most. A definer function that resolves names
through the caller's search path can be tricked into calling an object the caller created, with the owner's rights.
`pg_temp` has to be listed last, because when it is missing PostgreSQL searches it first.

That is easy to get right once and easy to forget in the next function, so it is not left to review. A test reads
`pg_proc` and checks every `SECURITY DEFINER` function in the database, including ones that do not exist yet, for a
fixed `search_path` without `public` or `$user`, `pg_temp` last, and no `EXECUTE` for `PUBLIC`.

## Proving it: tests that read the catalog, not my intentions

The isolation tests run against real PostgreSQL in
Testcontainers, with the same role script as production, and they are built so that a new table, endpoint or function
is covered without anyone remembering to add a test.

**Catalog tests.** One test lists every table with a `tenant_id` column from `pg_class` and fails if any of them lacks
RLS enabled, RLS forced, or a policy. A second test classifies every table in the database as tenant-scoped or listed as
deliberately global, with a decision behind each listed table; an unlisted table without tenant isolation fails it.
Others check that the app role owns nothing and that each attempt to switch RLS off fails with `insufficient_privilege`.

**Pool test.** A test host with a pool of exactly one connection runs a request as tenant A, then borrows the same
backend process (same `pg_backend_pid()`) and checks that it carries no tenant and sees zero rows. A companion test
proves that a session-level `SET` *would* leak on that setup, so the green result means something.

**The endpoint suite.** This is the one I would show first in an interview. It enumerates every route of the running
API and attacks each one:

```csharp
var seed = await IsolationSeed.CreateAsync(database, Token);
seed.DemoSandbox = await FreezeDemoTemplatesAsync();
var endpoints = database.Api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();

var report = await EndpointIsolationSuite.RunAsync(database.Api, database, seed, endpoints, Token);
await PublishAsync(report);

Assert.NotEmpty(report.Cases);
Assert.Equal(endpoints.Sum(endpoint => EndpointIsolationSuite.MethodsOf(endpoint).Count), report.Cases.Count);
Assert.Empty(report.Violations);
```

([EndpointIsolationTests.cs](https://github.com/meryemcilingir/tonoz/blob/v0.1.1/backend/tests/HospitalityOS.TenantIsolationTests/Endpoints/EndpointIsolationTests.cs#L25-L34))

It signs in as tenant A through the real login and property selection, as a user holding every role so that
authorization never stops a request before the isolation logic is reached. Then it calls each endpoint with tenant B's
ids in the route and in id-like body properties. A violation is any 5xx, any of B's markers in the response, B's route
id answered with anything but 403 or 404, B's body ids answered with 2xx, or any change to B's data, measured as a
checksum over every tenant table before and after each call. A route parameter for which the seed has no resource of B
fails the suite, so a new endpoint cannot slip through untested.

At v0.1.1 that is 95 checks across 74 endpoints with zero violations. The README badge reads a JSON file that the suite
writes, and CI fails if the committed numbers differ from the run, so the number on the badge is the one CI verified.

**Testing the tests.** Each of these checks has a companion that proves it can fail: a fake API with an endpoint that
echoes B's data, one that writes to B past RLS, and one with an unknown route parameter, all of which the suite must
report. And for each layer I made a deliberate break and watched the right test go red. Removing `FORCE` failed three
tests. Turning `SET LOCAL` into `SET` failed the pool test. Granting `hos_app` `BYPASSRLS` failed nine. Removing an EF
filter failed the two filter tests, which run as a superuser on purpose so that RLS cannot hide a missing filter.
Removing `NULLIF` failed two tests with `22P02`.

## Trade-offs, and what I would do differently

**Every query pays for a transaction.** `SET LOCAL` needs one, so even a read opens `BEGIN`, sets the tenant and
commits. It is one extra statement per unit of work, and it rules out patterns such as streaming a long result outside
a unit of work.

**Two filters, two sources of truth.** EF filters and RLS express the same rule twice. I keep both because they fail
differently and the filter carries the property scope, but a newcomer has to understand why both exist.

**The platform role is a standing exception.** `hos_platform` bypasses RLS by design. It is narrow and tested, but if I
started again I would try harder to avoid it, for example by giving the outbox a small tenant-less index table, so
that no role in the system can read across tenants at all.

**The endpoint suite is heavy and its seed grows.** It signs in and attacks every endpoint against real PostgreSQL,
and every new kind of resource needs an entry in the seed. I accepted that because opting new endpoints in by hand is
how coverage quietly rots.

**Property scope lives only in the application.** RLS enforces the tenant, not the hotel inside it, because one user may
legitimately switch between a chain's properties. A missing property filter would show a colleague's hotel in the same
group, not a stranger's. I chose that on purpose, but it is the one boundary the database does not back up, and the
next thing I would look at moving into a policy.

**What this does not solve.** Shared-schema isolation does not give per-tenant restore, and a heavy tenant can slow the
others. For hotels of 20 to 150 rooms that is an acceptable trade; at a different scale I would revisit it.

## Closing

None of the four layers is new. What made the difference for me was treating isolation as something to prove
continuously: tests that read the database catalog and the endpoint list instead of a list I maintain, and break
attempts that show each test can fail. The rule is enforced by the database, and checked by the build on every push.

The code is source-available on GitHub: [github.com/meryemcilingir/tonoz](https://github.com/meryemcilingir/tonoz).
More about the product: [tonoz.app](https://tonoz.app).
