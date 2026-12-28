# Platform Module

Status: In progress (tenant registry and RLS, task 0.6) · Schema: `platform` · Owner docs: `modules.md` row #1 · First release: v0.1

## 1. Purpose
Source of truth for tenants, the property registry, plans/limits, feature flags and the demo sandbox lifecycle (ADR-0006). It does **not** own users (Identity) or room structure (PropertySetup).

## 2. Aggregates and key entities
- **Tenant** (`Id: TenantId`, `Name` ≤ 200, `Status: Active|Suspended`, `IsDemo`, `CreatedAt`) — `Tenant.Create(name, isDemo, clock)`.
- **Property** (`Id: PropertyId`, `TenantId`, `Name` ≤ 200, `Status: Active|Inactive`, `CreatedAt`) — `Property.Create(tenantId, name, clock)`.

Plan, demo expiry and template source (`02-domain/entities.md`) are added with the features that use them (demo
sandboxes, task 2.9). `TenantId`/`PropertyId` are shared strongly typed ids in BuildingBlocks (`Tenancy/`), uuid v7 from
the injected clock.

## 3. Features (vertical slices)
| Feature | Type | Endpoint | Permission | Rules | Release | Status |
|---|---|---|---|---|---|---|

| Failed outbox messages | Platform admin (no dispatcher, `IOutboxAdministration` as `hos_platform`) | `GET /api/outbox-messages` | `platform.outbox.manage` | E3 | v0.1 | Done (0.8) |
| Replay a failed message | Platform admin | `POST /api/outbox-messages/{id}/replay` (204/404/409) | `platform.outbox.manage` | E3 | v0.1 | Done (0.8) |
| Create a demo sandbox | Anonymous, demo mode only (no dispatcher, `DemoSandboxes`) | `POST /api/demo/sandboxes` (201/429/503) | exemption (public demo), 3 per IP per hour | T6 | v0.1 | Done (2.9) |
| Delete expired sandboxes | Background service, every 5 min (demo mode only) | — | — | T6 | v0.1 | Done (2.9) |
| RLS diagnostic | Anonymous with `X-Demo-Token`, demo mode only, read-only as `hos_app` | `GET /api/demo/sandboxes/{id}/diagnostics/rls` (200/404) | exemption (public demo) | T6 | v0.1 | Done (2.11) |
| Sandbox status / reset | Anonymous with `X-Demo-Token`, demo mode only | `GET`, `DELETE /api/demo/sandboxes/{id}` (200/204/404) | exemption (public demo) | T6 | v0.1 | Done (2.10) |

Platform-wide endpoints work across tenants without a tenant context, so they are not dispatched commands (no tenant
unit of work); they call platform infrastructure services that use `hos_platform`.

**Demo sandboxes (task 2.9, ADR-0006, ADR-0018).** `POST /api/demo/sandboxes` clones the two frozen demo templates —
the template hotel (tenant "Aurora Hotels") and its sibling "Harbor City Hotel" — into two new demo tenants with their
dates moved to today, and answers the sandbox id, the visitor's demo token (shown once; stored as SHA-256), the expiry
and both hotels (tenant id, name, accent colours); `Server-Timing: sandbox;dur=…` reports the time. The registry row is
written first (`hos_platform`), then both clones run in parallel, one `hos_app` transaction each
(`Infrastructure/Cloning/TenantCloner`, catalog-driven, under RLS); a failure deletes what was committed. At most
`Demo:MaxActiveSandboxes` (50) active sandboxes: one more deletes the oldest. `DemoSandboxCleanupService` deletes
expired sandboxes (`Demo:SandboxLifetime`, 3 h) every `Demo:CleanupInterval` (5 min) through
`platform.delete_demo_tenant`. Everything demo is registered only when `Demo:Enabled` is true (Development, tests,
the hosted demo), so the endpoint does not exist anywhere else (T6, tested). 503 `demo.unavailable` while no templates
exist.

## 4. Contracts exposed (`Platform.Contracts`)
- Queries: `IPropertyRegistry.IsActivePropertyAsync(PropertyId)` (task 0.7) — runs in the caller's unit of work and
  tenant context, so a property of another tenant is reported as absent. Used by Identity's permission resolution to
  reject a `pid` that is not an active property of the token's tenant.
- `ITenantDirectory.DescribeAsync(tenants, allPropertiesOf, properties)` (task 0.12a, ADR-0013 §9) — names of active
  tenants and properties for the property picker. Only inside the verified tenant-less sign-in unit of work (throws
  otherwise); implemented by the definer function `platform.directory_names` (migration `TenantDirectory`), which reads
  each requested tenant in that tenant's own RLS context and answers nothing unless `app.user_id` is set and
  `app.tenant_id` is not. `EXECUTE` for `hos_app` only.
- `IDemoTemplates` (task 2.9): `ExistsAsync(key)` and `SnapshotAsync(key, source tenant, time zone)` — freezes a
  seeded demo hotel as a template tenant. Used only by the Development seed process (`seed-demo`).
- `IDemoSandboxAccess` (task 2.10): `Enabled` and `VerifyAsync(sandbox, token)` → the sandbox's two tenants when the token matches, it has not expired and both are demo tenants (T6); used by Identity's demo role switch.
- `DirectoryTenant` carries the tenant's accent colours (`AccentLight`, `AccentDark`, additive, task 2.9).
- Commands (only for orchestrators / transactional exceptions): none yet.

Sync dependencies: None (bottom of the sync graph). Identity and PropertySetup depend on `Platform.Contracts`.

## 5. Events
- Published: none yet.
- Consumed: none yet.

## 6. Realtime
None yet.

## 7. Data
`PlatformDbContext` (internal, `ModuleDbContext`), schema `platform`, migrations in `Infrastructure/Migrations`
(history table `platform.__ef_migrations_history`). Owner of all objects: `hos_migrator` (ADR-0012).

| Table | Key columns | Tenant isolation |
|---|---|---|
| `platform.tenants` | `id` (PK), `name`, `status`, `is_demo`, `created_at`; `accent_light`, `accent_dark` (`#RRGGBB`, checked), `demo_expires_at` (only for demo tenants) — task 2.9 | Forced RLS on `id = app.tenant_id`; EF filter `Id == CurrentTenantId` |
| `platform.demo_templates` | `key` (PK: `aurora`, `harbor`), `template_tenant_id` (FK, unique), `template_day`, `time_zone_id`, `created_at` | Tenant-less registry: no rights for `hos_app`; `hos_platform` SELECT/INSERT |
| `platform.demo_sandboxes` | `id` (PK), `primary_tenant_id`, `sibling_tenant_id` (unique), `token_hash`, `created_at`, `expires_at` (indexed) | Tenant-less registry: no rights for `hos_app`; `hos_platform` SELECT/INSERT/DELETE |
| `platform.tenant_clone_rows` | `clone_id`, `table_name`, `data` (row-type text); unlogged | Staging of one clone, emptied in its own transaction |
| `platform.demo_template_rows` | `template_key`, `table_name`, `data` (row-type text) | The frozen templates' rows, staged once (signature in `demo_templates.staged_signature`); demo data only, `hos_app` |

Functions (task 2.9): `platform.clone_dates(text, days)` moves ISO dates inside text; `platform.delete_demo_tenant(uuid)`
(SECURITY DEFINER, `EXECUTE` for `hos_app`) deletes one demo sandbox tenant completely and refuses others (T6).
| `platform.properties` | `id` (PK), `tenant_id` (FK → tenants, restrict), `name`, `status`, `created_at`; index `(tenant_id, id)` | Forced RLS on `tenant_id`; EF filter `TenantId == CurrentTenantId` |

Add a migration (from `backend/`, after `dotnet tool restore`):
`dotnet ef migrations add <Name> --project src/Modules/Platform/HospitalityOS.Modules.Platform --startup-project src/Modules/Platform/HospitalityOS.Modules.Platform --output-dir Infrastructure/Migrations`
(design-time factory, no database needed). Change the generated classes to `internal` and call
`EnableTenantRowLevelSecurity` for every new tenant-scoped table; the migration test fails otherwise.

## 8. Tests
- `tests/Modules/HospitalityOS.Modules.Platform.Tests` (Testcontainers): T1 query filters alone over a superuser
  connection (RLS bypassed on purpose, with a companion test proving the bypass), mapping round trip, enlisting in the
  unit of work, `SET LOCAL` through the EF interceptor outside the dispatcher (including single-row saves), fail closed
  without tenant context or transaction.
- `tests/HospitalityOS.TenantIsolationTests` covers the platform tables in the RLS, migration and role tests, and
  `platform.directory_names` (`TenantDirectoryFunctionTests`: only in the verified sign-in context, only requested active
  entries, no tenant left set; plus the catalog test of every definer function).
- Architecture tests (`HospitalityOS.ArchitectureTests`) cover the module automatically: no dependency on other modules' internals, only `PlatformModule` is public, Contracts free of EF Core/ASP.NET Core/infrastructure, acyclic sync graph.

- `DemoSandboxTests` (task 2.9): clone with new ids, moved dates (also inside JSON and links), new password-less users,
  re-hashed QR codes, template untouched; T6 — no demo route with `Demo:Enabled=false`, `delete_demo_tenant` refuses the
  real hotel and the templates; clean-up deletes every row of both tenants and their users; the oldest sandbox goes
  above the cap; 429 above the per-IP limit; the security event and the application role's missing read right.
- `DemoTemplateSeedTests` (Simulation, full template): a sandbox in under 2 s with the exact picture on the seed day
  and a day later, Harbor isolated from Aurora (404).

## 9. Open issues / decisions
- Composition: `PlatformModule.AddPlatformModule()` registers handlers and validators of the module assembly; `PlatformModule.MapPlatformEndpoints()` maps its endpoints (REST resource routes, conventions.md §3; none yet).

**Task 5.9 (v0.4) — feature flags:** `platform.feature_flags` (`tenant_id`, `scope` Tenant/Property, `scope_id`, `key`, `value`, `updated_by`, `updated_at`; unique per tenant, scope, scope id and key; forced RLS; audited). Catalog in code: `automations`, `housekeeping.smart-order` (both on by default). `IFeatureFlags.IsEnabledAsync(key)` = property value, else tenant value, else default. `GET /api/feature-flags`, `PUT /api/feature-flags/{key}` `{scope, value|null}` (`property.setup.manage`; scope Tenant also `org.properties.manage`, else 403 `platform.flag_scope_not_allowed`).
