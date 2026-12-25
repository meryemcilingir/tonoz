# Identity Module

Status: In progress (sign-in, sessions, role templates and permissions, task 0.7) · Schema: `identity` · Owner docs: `modules.md` row #2 · First release: v0.1

## 1. Purpose
Source of truth for users, memberships, roles, permissions, scoped role assignments, invitations and staff token issuing. It does **not** own guest profile data (Guests) nor guest access tokens (FrontDesk, next to the stay — ADR-0022, task 3.1).

## 2. Aggregates and key entities
| Entity | Scope | Notes |
|---|---|---|
| `User` | global (no tenant, no RLS) | E-mail (normalised, unique), display name, locale, status, ASP.NET Core Identity password hash, failed-login count + lockout end (Identity defaults: 5 attempts → 5 min), `IsPlatformAdmin` (role PA) |
| `Membership` | tenant (RLS + own-rows read) | User N—N Tenant; `Active`/`Suspended` |
| `RoleAssignment` | tenant (RLS + own-rows read) | `(User, RoleCode, ScopeType Organization/Property, ScopeId)`; organisation scope id = tenant id (check constraint); role = system template code until custom roles (v1.0) |
| `UserSession` | global | One sign-in (`sid`); selected tenant/property; revoked by logout, refresh-token reuse or a disabled user |
| `RefreshToken` | global | SHA-256 hash of a 256-bit token, single use (`used_at`), 7-day lifetime per rotation |
| `SystemRoleTemplates` | code | PA, OW, GM, FDM, REC, HKS, HK, MTS, TEC, FBM, KIT, SRV transcribed from the permission matrix; `night-audit.run` for REC and `audit.view` for PA are conditional (◐⁴, ◐¹⁰) and not granted by the template |

Tenant-less access is decided in ADR-0013 (rule T7).

## 3. Features (vertical slices)
| Feature | Type | Endpoint | Permission | Rules | Release | Status |
|---|---|---|---|---|---|---|
| `Login` | Command, tenant-less | `POST /api/sessions` | exempt (anonymous, sign-in flow) | T7 | v0.1 | Done (0.7) |
| `RefreshSession` | Command, tenant-less | `POST /api/sessions/current/refresh` | exempt (anonymous, cookie) | T7 | v0.1 | Done (0.7) |
| `Logout` | Command, tenant-less | `DELETE /api/sessions/current` | exempt (anonymous, cookie or `sid`) | T7 | v0.1 | Done (0.7) |
| `SelectProperty` | Command, tenant-less | `POST /api/sessions/current/select-property` | exempt (authenticated, no tenant needed) | T7 | v0.1 | Done (0.7) |
| `GetEffectivePermissions` | Query, tenant | — (used by the permission policy) | — | T1, T2 | v0.1 | Done (0.7) |
| `GetMyPermissions` | Endpoint over `IPermissionResolver` | `GET /api/me/permissions` | exempt (authenticated, own permission set) | T1, T2 | v0.1 | Done (0.12a) |
| `InviteStaff` | Command | `POST /api/invitations` `{ email, roleCode, propertyId?, language? }` → 201 | `staff.invite` | I1, I2 | v0.2 | Done (3.8) |
| `ListInvitations` / `GetGrantableRoles` | Query | `GET /api/invitations`, `GET /api/invitations/grantable-roles` | `staff.invite` | I2 | v0.2 | Done (3.8) |
| `ResendInvitation` / `RevokeInvitation` | Command | `POST /api/invitations/{id}/resend`, `DELETE /api/invitations/{id}` | `staff.invite` | I1 | v0.2 | Done (3.8) |
| `PreviewInvitation` | Query, located | `POST /api/invitations/lookup` `{ token }` | exempt (anonymous, `invitation-entries` per IP) | I1 | v0.2 | Done (3.8) |
| `AcceptInvitation` | Command, located | `POST /api/invitations/acceptances` `{ token, displayName, password }` | exempt (anonymous, per IP) | I1, I3 | v0.2 | Done (3.8) |
| `AcceptInvitationAsCurrentUser` | Command, located in own scope | `POST /api/invitations/acceptances/current-user` `{ token }` | exempt (authenticated) | I3 | v0.2 | Done (3.8) |
| `RequestPasswordReset` | Command, tenant-less | `POST /api/password-resets` `{ email }` → 202 always | exempt (anonymous, `password-resets` per IP) | I4 | v0.2 | Done (3.8) |
| `ResetPassword` | Command, tenant-less | `POST /api/password-resets/confirmations` `{ token, newPassword }` → 204 | exempt (anonymous, per IP) | I1, I4 | v0.2 | Done (3.8) |

- **Login** (`{ email, password }`): unknown e-mail, wrong password, disabled or locked-out user → 401 `auth.invalid_credentials` (one answer; unknown e-mails still pay for a hash check). No active membership and not a platform admin → 403 `auth.no_active_membership`. Success → 200 `SessionResponse` + refresh cookie. The session starts in the only tenant (if exactly one) and the only property-scoped property there (if exactly one); otherwise the client calls `SelectProperty`.
- **RefreshSession**: consumes the cookie's token with an atomic conditional update and issues the next one. Unknown/expired token or ended session → 401 `auth.invalid_refresh_token`; a consumed token → session revoked, 401 `auth.refresh_token_reused` (of parallel refreshes with one token exactly one wins). A suspended membership or removed role drops the selection to what the user still has.
- **Logout**: revokes the session of the cookie (or of the access token's `sid`), clears the cookie, always 204.
- **SelectProperty** (`{ tenantId, propertyId? }`): needs a live session (`sid` of the access token) → else 401 `auth.session_invalid`; an active membership → else 403 `auth.not_a_member`; for a property, an assignment covering it → else 403 `auth.property_not_assigned`. Returns a new access token; the refresh token is kept and later refreshes continue in the new context.
- `SessionResponse`: `accessToken`, `accessTokenExpiresAt`, `user { id, email, displayName, locale, isPlatformAdmin }`, `tenantId`, `propertyId`, `roleAssignments [{ tenantId, roleCode, scopeType, scopeId }]` (only tenants with an active membership), `tenants [{ id, name, properties [{ id, name }] }]` (since 0.12a: the selectable active tenants and properties with names, via `Platform.Contracts.ITenantDirectory`, ADR-0013 §9).
- **GetMyPermissions** (`GET /api/me/permissions`): `{ tenantId, propertyId, permissions[] }` for the token's context, sorted; the same `IPermissionResolver` as the permission policy (platform permissions from the claim, tenant permissions under RLS). Empty without a tenant. `Cache-Control: no-store`. Responses are `Cache-Control: no-store`. Permissions are not included.
- Rejections that must be stored (failed-login count, revocation on reuse) are returned as a successful command whose `SessionOutcome` carries the error, so the unit of work commits them (ADR-0013 §6).

## 4. Contracts exposed (`Identity.Contracts`)
- Queries: `IIdentityApi` (tasks 2.2/2.4/2.7, owner 2026-12-15) — `HasPermissionAsync(userId, permission)`: is the user an active user with an active membership in the **current** tenant and a role covering the **current** (active) property that grants the permission; `ListWithPermissionAsync(permission)`: those users as `StaffMember(id, displayName)` (no e-mail, no roles), ordered by name. Same rules as `GetEffectivePermissions`; another tenant's or property's user never qualifies. Used to check assignees on the server (never trust a client's id) and to resolve notification recipients.
- The module implements `BuildingBlocks.Authorization.IPermissionResolver` (platform permissions from the `platform` claim; tenant permissions via `GetEffectivePermissions`, cached per request scope).
- Commands (only for orchestrators / transactional exceptions): none yet.

Sync dependencies: `Platform.Contracts` (`IPropertyRegistry`: is the active `pid` an active property of the tenant; `ITenantDirectory`: names for the property picker). Housekeeping, Maintenance and Notifications depend on `Identity.Contracts` (queries).

## 5. Events
- Published: none yet.
- Consumed: none yet.

## 6. Realtime
None yet.

## 7. Data
Schema `identity` (migration `InitialIdentity`):
- `users` (unique `normalized_email`), `sessions` (`selected_tenant_id`, `selected_property_id`, `revoked_at`, `revocation_reason`), `refresh_tokens` (unique `token_hash`, `used_at`, cascade with the session) — global tables, listed in the tenant-less allow list of the isolation tests.
- `memberships` (unique `(tenant_id, user_id)`), `role_assignments` (unique `(tenant_id, user_id, role_code, scope_type, scope_id)`, check `scope_type <> 'Organization' OR scope_id = tenant_id`) — `EnableTenantRowLevelSecurity` + `EnableOwnRowsRead` (`own_rows_read FOR SELECT` on `app.user_id`).
- New migration: `dotnet ef migrations add <Name> --project src/Modules/Identity/HospitalityOS.Modules.Identity --startup-project src/Modules/Identity/HospitalityOS.Modules.Identity --output-dir Infrastructure/Migrations` (make it `internal`).

Tokens: access token HS256 from `Auth:Jwt` (`Issuer`, `Audience`, `SigningKey` base64 ≥ 256 bits — secret, `Auth__Jwt__SigningKey`; `AccessTokenLifetime` 15 min; `RefreshTokenLifetime` 7 days). Refresh cookie `hos_refresh`: `HttpOnly; Secure; SameSite=Strict; Path=/api/sessions/current`.

## 8. Tests
- `InvitationTests`, `PasswordResetTests` (task 3.8): acceptance for new and existing accounts, links stored as hashes, the owner's break attempts (reused/expired/revoked/replaced links, roles and properties the inviter lacks, another account, another tenant's invitations, failed SMTP shown as failed; reset link reused/expired/superseded, only its own user, same answer for every e-mail, limits per IP and account).
- `HospitalityOS.Modules.Identity.Tests` (real API, JWT, Testcontainers): login (claims, cookie attributes, generic failures, memberships, multi-tenant, organisation level, platform admin, own assignments only — T7), lockout with a fake clock, refresh rotation, reuse detection, parallel refresh, expiry, logout, property selection, the permission policy over test endpoints with `RequirePermission`, the role templates against the matrix parsed from `security-and-authorization.md`, and the endpoint catalogue (all endpoints declare a permission; the exemptions are pinned).
- `SignInProtectionTests` (task 2.9): 429 for login and refresh above the per-IP limit, security events without personal data.
- `HospitalityOS.TenantIsolationTests`: `own_rows_read` with raw SQL (A cannot see B's memberships, own rows are read-only, no insert without tenant), the tenant-less unit of work, the table classification.
- `HospitalityOS.ArchitectureTests`: only the four sign-in requests implement `ITenantlessRequest`.

## 9. Open issues / decisions
- Composition: `IdentityModule.AddIdentityModule()` registers the module; `MapIdentityEndpoints()` maps `/api/sessions`.
- Permission cache per user + property (security-and-authorization.md §1) is not implemented yet: one read-only unit of work per permission-protected request. Add together with the tenant-prefixed cache wrapper (T5).
- Invitations and password reset (task 3.8, ADR-0024): users are created only by accepting an invitation; tests still seed users with SQL. E-mails leave through the bounded mail queue (`IMailOutbox`, MailKit, Mailpit locally); the invitation row keeps the delivery status (`Queued`/`Sent`/`Failed`, `InvitationEmailStatusSink`). Invitation links locate their tenant (`TenantLocator` `identity.invitation`, column grant on `token_hash, tenant_id, property_id`). Errors: `identity.invitation_invalid` (404), `identity.role_not_grantable`, `identity.invite_other_property`, `identity.invitation_other_account` (403), `identity.already_member`, `identity.invitation_closed`, `identity.invitation_sign_in_required` (409), `identity.property_required`, `identity.reset_link_invalid` (422). Security events: `invitation.created`, `invitation.accepted`, `invitation.refused`, `password_reset.requested` (`sent`, `limited`, `unknown_account`, `inactive`), `password_reset.completed`. New password: at least 10 characters. Known limit: an account without any active membership cannot sign in and so cannot accept (ADR-0024).
- Rate limiting (task 2.9): login 10 and refresh 30 requests per minute per client IP (`RateLimiting:*`), 429 `rate_limit.exceeded` with `Retry-After`; the lockout stays per account.
- Security events (task 2.9): login succeeded/failed (reason: `unknown_account`, `no_password`, `wrong_password`, `wrong_password_locked_out`, `locked_out`, `disabled`, `no_membership`; never the e-mail) and refresh-token reuse are written to `audit.security_events` through `ISecurityEventLog` (security-and-authorization.md §7).
- Demo role switch (task 2.10, ADR-0007): `POST /api/demo/sandboxes/{id}/switch-role` — the fifth tenant-less request (architecture test updated, T7), mapped only in demo mode; asks Platform's `IDemoSandboxAccess`, finds the seeded user with the role in the demo tenant's context, starts a session without a refresh token; security event `demo.role_switched`. Tests: `DemoRoleSwitchTests`.
- The session response's tenants carry the tenant's accent colour (`accent: { light, dark }`, additive, task 2.9).
