# Security and Authorization

## 1. Authentication

| Principal | Mechanism | Lifetime |
|---|---|---|
| Staff | ASP.NET Core Identity (password hashing, lockout) → JWT access token + rotating refresh token (stored hashed, httpOnly cookie for refresh) | Access 15 min, refresh 7 days, rotation with reuse detection |
| Guest | Guest access token behind the QR code (random 256-bit, stored hashed), bound to one Stay; static in-room QR requires last-name verification (rules G1–G4). Exchanged for a 15-minute guest JWT with its own audience (ADR-0022) | Minted at the desk on demand or by a verified room QR, revoked in the check-out transaction or by reception (room move keeps the stay and its tokens) |
| Demo visitor | Real staff JWTs for seeded demo users of the visitor's sandbox tenant (ADR-0007) | Until sandbox expiry |
| Platform admin | Staff auth + `platform` claim; MFA required (v1.0) | As staff |

Claims in the staff JWT: `sub`, `tid`, `pid` (active property), `perm` is **not** embedded (permissions resolved server-side and cached per user+property, invalidated on role change) to keep tokens small and revocation fast.

**Current state (task 0.7, ADR-0013):** JWT bearer (`Microsoft.AspNetCore.Authentication.JwtBearer`), HS256 with
`Auth:Jwt:SigningKey` (base64, ≥ 256 bits, secret; the API refuses to start without it), issuer/audience validated,
30 s clock skew, claim names kept (`MapInboundClaims = false`). Access token claims: `sub`, `sid` (session), `jti`,
`tid`/`pid` when a tenant/property is selected, `platform=true` for platform admins. Endpoints: `POST /api/sessions`
(login), `POST /api/sessions/current/refresh`, `DELETE /api/sessions/current` (logout),
`POST /api/sessions/current/select-property`. The refresh token is a 256-bit random value in the cookie `hos_refresh`
(`HttpOnly; Secure; SameSite=Strict; Path=/api/sessions/current`), stored as SHA-256, single use; reuse of a consumed
token revokes the session. Passwords: ASP.NET Core Identity's `PasswordHasher` (PBKDF2); lockout per Identity defaults
(5 failed attempts → 5 minutes); every credential failure answers 401 `auth.invalid_credentials`. Details:
`03-modules/identity.md`.

**Why not Keycloak/external IdP:** free but adds an operational component and a learning curve that do not serve the portfolio story. SSO for customers can be added later behind the same JWT validation.

## 2. Authorization model

- **Permission**: constant string defined in code, grouped per module (`reservations.create`). New permissions only via code.
- **Role**: named set of permissions. System role templates ship with the product; tenants can clone and customise them (v1.0).
- **Role assignment**: `(User, Role, ScopeType = Organization | Property, ScopeId)`.
- **Resource-based rules**: checks on the specific resource on top of permissions — "own" tasks, amount limits, department boundaries. Implemented in feature handlers (they need the loaded resource).
- **User ids from clients are never trusted** (owner, 2026-12-15): a command that names another user — the assignee of a cleaning task or a work order — asks Identity (`IIdentityApi.HasPermissionAsync`) whether that user holds the executing permission (`hk.tasks.execute` / `workorders.execute`) in the **current tenant and property**; otherwise 422 (`*.assignee_not_eligible`) and nothing is written. Tested with a user of another tenant, of another property of the same tenant, without the permission and with an unknown id.
- **No privilege escalation**: a user can only grant roles whose permissions are a subset of their own effective permissions at that scope.
- Every endpoint declares exactly one permission (or `guest.*` capability). A startup check fails if an endpoint has none.

**Current state (task 0.7):**
- Permissions are constants in `BuildingBlocks.Authorization.Permissions` (one nested class per area; strings only, so
  the Identity role templates can reference every module's permissions). New permission = new constant + matrix row.
- System role templates live in code (`Identity/Domain/Roles/SystemRoleTemplates`); a test parses the matrix in §4 and
  compares it cell by cell. ◐ cells grant the permission (the limit is a handler check), except `night-audit.run` for
  REC (note 4: only when the property grants it) and `audit.view` for PA (note 10: only during impersonation).
- Role assignments: `identity.role_assignments (tenant_id, user_id, role_code, scope_type, scope_id)`; organisation
  scope covers every property of the tenant, property scope exactly one.
- Endpoints declare access with one of: `RequirePermission(Permissions.X)` (authenticated + tenant context, except
  `platform.*` permissions, + the permission), `AllowAnonymousWithoutPermission(reason)` (health probes, login, refresh,
  logout, demo sandboxes, `GET /api/deployment` — one boolean for the demo notice), `RequireAuthenticatedWithoutPermission(reason)` (property selection; since 0.12a also `GET /api/me/permissions`, the
  caller's own permission set for the UI, resolved exactly like the permission policy). `app.VerifyEndpointPermissions()` makes
  the API fail at startup when an endpoint declares none, two, or a permission and an exemption; a test pins the
  exemption list.
- Per request, `IPermissionResolver` (Identity) returns platform permissions for the `platform` claim plus the union of
  the templates of every assignment that covers the active tenant/property; nothing when the membership is not active
  or the `pid` is not an active property of the tenant (`Platform.Contracts.IPropertyRegistry`). Resolved once per
  request in its own read-only unit of work; not cached across requests yet.
- Realtime hubs (task 0.11) use `RequireTenantWithoutPermission(reason)` (authenticated + tenant, pinned exemption):
  the hub derives groups from the caller's permissions per connection. The access token may come as `access_token` in
  the query string, on `/hubs/*` only (browsers cannot set headers on WebSocket upgrades).
- Answers: no/invalid token → 401 `auth.unauthenticated`; no tenant → 403 `tenant.context_missing`; missing permission →
  403 `auth.permission_denied` (all ProblemDetails with `traceId`).

## 3. Roles

| Code | Role | Typical scope |
|---|---|---|
| PA | Platform Admin | Platform |
| OW | Owner / Org Admin | Organization |
| GM | General Manager | Property |
| FDM | Front Office Manager | Property |
| REC | Receptionist | Property |
| HKS | Housekeeping Supervisor | Property |
| HK | Housekeeper | Property |
| MTS | Maintenance Supervisor | Property |
| TEC | Technician | Property |
| FBM | F&B Manager | Property |
| KIT | Kitchen Staff | Property |
| SRV | Service / Runner | Property |

## 4. Permission matrix

● allowed · ◐ own/limited (see notes) · — denied

| Permission (group) | PA | OW | GM | FDM | REC | HKS | HK | MTS | TEC | FBM | KIT | SRV |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| platform.tenants.manage | ● | — | — | — | — | — | — | — | — | — | — | — |
| platform.impersonate (audited) | ● | — | — | — | — | — | — | — | — | — | — | — |
| platform.outbox.manage (failed events, replay) | ● | — | — | — | — | — | — | — | — | — | — | — |
| org.properties.manage | — | ● | — | — | — | — | — | — | — | — | — | — |
| staff.invite / staff.manage | — | ● | ● | ◐¹ | — | ◐¹ | — | ◐¹ | — | ◐¹ | — | — |
| roles.manage | — | ● | ◐² | — | — | — | — | — | — | — | — | — |
| property.setup.manage | — | ● | ● | — | — | — | — | — | — | — | — | — |
| rates.manage | — | ● | ● | ● | — | — | — | — | — | — | — | — |
| reservations.view | — | ● | ● | ● | ● | ◐³ | — | — | — | — | — | — |
| reservations.create / modify / cancel | — | — | ● | ● | ● | — | — | — | — | — | — | — |
| reservations.assign-room | — | — | ● | ● | ● | — | — | — | — | — | — | — |
| inventory.overbook | — | — | ● | ● | — | — | — | — | — | — | — | — |
| stays.check-in / check-out / move / extend | — | — | ● | ● | ● | — | — | — | — | — | — | — |
| night-audit.run | — | — | ● | ● | ◐⁴ | — | — | — | — | — | — | — |
| folio.view | — | ● | ● | ● | ● | — | — | — | — | ◐⁵ | — | — |
| folio.post-charge | — | — | ● | ● | ● | — | — | — | — | ● | — | — |
| folio.reverse | — | — | ● | ● | ◐⁶ | — | — | — | — | — | — | — |
| folio.reverse-above-limit | — | — | ● | ● | — | — | — | — | — | — | — | — |
| payments.record | — | — | ● | ● | ● | — | — | — | — | — | — | — |
| guests.view | — | ● | ● | ● | ● | ◐⁷ | ◐⁷ | — | — | ◐⁷ | — | ◐⁷ |
| guests.view-sensitive (ID documents) | — | — | ● | ● | ● | — | — | — | — | — | — | — |
| guests.export / erase | — | ● | ● | — | — | — | — | — | — | — | — | — |
| hk.board.view | — | ● | ● | ● | ● | ● | ◐ | ● | ◐ | — | — | — |
| hk.tasks.assign / inspect | — | — | ● | — | — | ● | — | — | — | — | — | — |
| hk.tasks.execute | — | — | — | — | — | ● | ◐ | — | — | — | — | — |
| workorders.create | — | — | ● | ● | ● | ● | ● | ● | ● | ● | ● | ● |
| workorders.assign / rooms.set-ooo | — | — | ● | — | — | — | — | ● | — | — | — | — |
| workorders.execute | — | — | — | — | — | — | — | ● | ◐ | — | — | — |
| workorders.photos.delete (erase a work order photo with a reason, audited; owner, 2026-12-26) | — | — | ● | — | — | — | — | ● | — | — | — | — |
| requests.create | — | — | ● | ● | ● | ● | ● | ● | ● | ● | ● | ● |
| requests.manage / sla.view | — | — | ● | ● | ● | ● | — | ● | — | ● | — | — |
| sla.policies.manage | — | ● | ● | — | — | — | — | — | — | — | — | — |
| recovery.cases.manage | — | — | ● | ● | — | — | — | — | — | — | — | — |
| recovery.compensate (folio credit; within the B6 limit granted, above it waits for the GM; sensitive, task 4.7) | — | — | ● | ● | — | — | — | — | — | — | — | — |
| recovery.compensation.approve (credit above the limit; sensitive, task 4.7) | — | — | ● | — | — | — | — | — | — | — | — | — |
| menu.manage / stock.manage | — | — | ● | — | — | — | — | — | — | ● | — | — |
| orders.view | — | — | ● | ● | ● | — | — | — | — | ● | ● | ● |
| orders.deliver (picked up, delivered) | — | — | — | — | — | — | — | — | — | ● | ● | ● |
| orders.prepare (accept, reject, preparing, ready) | — | — | — | — | — | — | — | — | — | ● | ● | — |
| orders.cancel-delivered (complaint after delivery; the room charge is reversed, task 3.5; sensitive, owner 2026-12-26) | — | — | ● | — | — | — | — | — | — | ● | — | — |
| concierge.configure / logs.view | — | ● | ● | — | — | — | — | — | — | — | — | — |
| automations.manage / dry-run | — | ● | ● | — | — | — | — | — | — | — | — | — |
| timeline.view | — | ● | ● | ● | ● | ● | — | ● | — | ● | — | — |
| reports.operational | — | ● | ● | ● | — | ● | — | ● | — | ● | — | — |
| reports.financial | — | ● | ● | ◐⁹ | — | — | — | — | — | — | — | — |
| audit.view | ◐¹⁰ | ● | ● | — | — | — | — | — | — | — | — | — |
| handover.write / view | — | — | ● | ● | ● | ● | ● | ● | ● | ● | ● | ● |
| handover.approve (approve a shift handover once, never one's own; task 3.9) | — | — | ● | ● | — | ● | — | ● | — | ● | — | — |
| notifications.view (own, task 2.7) | — | ● | ● | ● | ● | ● | ● | ● | ● | ● | ● | ● |

**Notes**
1. Department supervisors invite/deactivate only users of their own department and assign only less-privileged roles. Task 3.8 (ADR-0024, rule I2): FDM → REC, HKS → HK, MTS → TEC, FBM → KIT/SRV; GM every role but PA/OW at their property; OW every role but PA. Never another property, never an administrative or sensitive permission the inviter lacks — the owner alone may grant sensitive ones, each such invitation logged as the security event `invitation.sensitive_permission_granted_via_owner_invite` (owner, 2026-12-25) (`PermissionClassification` in BuildingBlocks classifies every permission as administrative, sensitive or operational; a test fails for an unclassified one).
2. GM manages roles within their property, never beyond their own permissions.
3. HKS sees arrivals/departures (name, ETA, VIP flag, room) but no rates or payments.
4. Only if the property grants night audit to the receptionist role.
5. F&B charges only. Task 3.5: applied in the late charges list (`GET /api/late-charges`): a caller with neither `payments.record` nor `reports.financial` sees only F&B late charges (ADR-0028).
6. Up to a property-defined amount (`ReversalLimit`); above it the permission `folio.reverse-above-limit` (FDM, GM; owner decision 2026-12-13 — v0.1 answers 403 `billing.reversal_above_limit`, the approval flow is planned for v1.0, roadmap 6.2).
7. Operational view only: name, room, language, department-relevant preferences (allergies for F&B, pillow type for HK). No contact or ID data. Task 3.7 (ADR-0025, rule GU2): HKS/HK see pillow, room location, **room-tagged** allergies and housekeeping notes; FBM/SRV see **food-tagged** allergies, dietary needs and F&B notes; contact data, consents and history are front office only. The mapping lives in `GuestDataAudience`.
8. Task 3.4 (owner, 2026-12-25): the runner's limit (only `Ready → PickedUp → Delivered`) became permissions of their own, each saying what it allows: `orders.prepare` (accept, reject, preparing, ready: FBM, KIT) and `orders.deliver` (picked up, delivered: FBM, KIT, SRV) replace `orders.update-status`. Like `hk.tasks.execute` and `workorders.execute`, both are execution permissions the GM does not hold.
9. Revenue reports, not owner-level reports.
10. Only during an active, reason-logged impersonation session.
11. Owner review, 2026-12-26: `orders.cancel-delivered` (it creates refunds) and `workorders.photos.delete` (it erases evidence that may show guests, GDPR) are **sensitive**, not execution permissions (`PermissionClassification`): an inviter needs to hold them to grant them, and an owner who grants them without holding them writes the security event of note 1.
12. Owner review, 2026-12-28 (task 4.7): `recovery.compensate` and `recovery.compensation.approve` are **sensitive**. A general manager's own recovery credit above the correction limit (B6) is granted without a second approval but always writes the security event `recovery.credit_self_approved_above_limit`; above the property's owner alert amount the owner (`org.properties.manage`) is notified.

## 5. Guest capabilities (token-based, fixed set)

`guest.stay.view` · `guest.folio.view-summary` · `guest.orders.create` (charge-to-room if eligible) · `guest.requests.create/view` · `guest.privacy.set` (DND/MUR) · `guest.concierge.chat` · `guest.preferences.manage` · `guest.consents.manage`.

Guests are not RBAC users. Keeping the guest surface separate from the staff model means a bug in role configuration can never give a guest staff powers.

**Current state (task 3.1, ADR-0022):** capabilities are constants in `BuildingBlocks.Authorization.GuestCapabilities`;
guest endpoints live under `/api/guest` and declare one with `RequireGuestCapability(…)` (the startup check refuses a
staff permission on the guest surface and a capability outside it). Authentication follows the path: `/api/guest/**`
and `/hubs/guest` accept only the guest JWT scheme (audience `<Audience>-guest`, claims `typ=guest`, `gat`, `stay`,
`tid`, `pid`, no `sub`), every other path only the staff scheme. Each guest request checks in FrontDesk that the token
is active and the stay in house (else 401 `guest.access_ended`). Anonymous guest entry: `POST /api/guest/sessions`
(token → JWT), `POST /api/guest/room-entry` (room code → `verify` / `no-stay`), `POST /api/guest/room-entry/verifications`
(room code + last name → device token + JWT); secrets only in bodies and URL fragments, answers `no-store`.
**Task 3.3:** `POST`/`GET /api/guest/requests` (`guest.requests.create`/`view`) and `GET`/`PUT /api/guest/privacy`
(`guest.privacy.set`) take the stay and room from the token only; a stay may create 5 requests per 15 minutes and have 10
open (S7). The guest hub `/hubs/guest` requires `guest.requests.view` and joins only the token's stay group.

## 6. Security controls

| Control | Implementation |
|---|---|
| Input validation | FluentValidation validator per command (Q7); reject unknown fields |
| Output | DTOs only; never serialise entities |
| Rate limiting | ASP.NET Core rate limiter: per user, per guest token, per IP (anonymous/demo). **Current state (task 2.9, 3.1):** fixed windows per client IP for login (10/min), refresh (30/min), new demo sandboxes (3/h), guest token exchange (30/min) and room QR entry/verification (10/min; plus the per-room lock of G4), 429 `rate_limit.exceeded` + `Retry-After`; the client IP comes from `X-Forwarded-For` only from the proxies/networks in `ForwardedHeaders:KnownProxies`/`KnownNetworks` (the compose stack trusts the private ranges in Development and raises the limits for E2E runs) |
| CORS | Explicit origins per environment |
| Headers | HSTS, CSP for Angular apps, `X-Content-Type-Options`, `Referrer-Policy`. **Guest app (task 3.2, ADR-0022 §7):** `default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; manifest-src 'self'; worker-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'; object-src 'none'`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer` — the E2E suite checks the header, that the HTML has no inline script, style or handler, and that pages load without a CSP violation |
| Secrets | Environment variables / user-secrets in dev; never committed; `.env.example` only. Docker Compose fails to start when a required secret is missing (`${VAR:?}`) |
| Infrastructure probes | `/health/live`, `/health/ready` return status only, never exception details. `GET /api/deployment` answers `{ demo }` (environment `Demo`) for the UI's demo notice; nothing else |
| Environments (deployment.md) | `Production`: demo features (`Demo:Enabled`) refused at start-up. `Demo` (hosted showcase): demo features always on and only within the limits (sandbox ≤ 3 h, ≤ 50 sandboxes, ≤ 3 new per IP and hour, rate limiting on), else no start-up (`DemoEnvironment`, `DemoEnvironmentTests`). The virtual clock (`seed-demo`) runs only in Development |
| Local ports | Docker Compose binds every published port to `127.0.0.1` |
| Password policy | Identity defaults + lockout; breached-password check later |
| Audit | Privileged changes (roles, folio reversals, overbooking, OOO, impersonation, data erasure, automation changes) |
| PII | Encrypted columns for ID documents; masked in logs; redacted before AI calls |
| Dependencies | Dependabot/Renovate + `dotnet list package --vulnerable` in CI |
| QR tokens | Unguessable (tokens 256 bits, room codes 128 bits, never derived), SHA-256 at rest, revoked in the check-out transaction (not on a room move, G3), rate-limited; secrets travel in URL fragments and bodies, and `access_token` query values are redacted from logs and traces (ADR-0022) |
| Demo | Demo endpoints only for `IsDemo` tenants; sandbox creation rate-limited per IP; global sandbox cap |

## 7. Audit log

Separate from domain events (events describe business facts for consumers; the audit log answers "who changed what" for accountability).

Fields: `Id, TenantId, PropertyId, UserId, ImpersonatorId?, Action, EntityType, EntityId, Before (jsonb), After (jsonb), Ip, UserAgent, CorrelationId, OccurredAt`.
Append-only, monthly partitions, retention configurable per tenant. Written by a `SaveChanges` interceptor for entities marked `[Audited]` plus explicit audit calls for non-entity actions (login, impersonation, export).

**Current state (task 0.9):** `[Audited]` (class) and `[NotAudited]` (property, e.g. secrets) in
`BuildingBlocks.Auditing`. `AuditSaveChangesInterceptor` is added to every module DbContext: it captures inserts
(`Created`, all values in `after`), updates (`Updated`, only the changed audited properties in `before`/`after`; an update
of unaudited properties only writes nothing) and deletes (`Deleted`, all values in `before`) before `SaveChanges`, and
inserts the entries after the save succeeded on the same connection and transaction — a rolled-back command leaves no
entry. Values are stored in their database form (ids as uuid, enums as text), property names camelCase; `entity_type`
is the schema-qualified table. `user_id` from the token, `tenant_id`/`property_id` from the tenant context,
`correlation_id` from `X-Correlation-Id`, `ip` and `user_agent` from the request. Audited entities can only be saved inside
a tenant unit of work (otherwise the save throws). Explicit audit calls (login, impersonation, export) and the
`audit.view` screen are not built yet; no entity is marked `[Audited]` yet — features mark theirs when they are built.

**Tenant-less security events (task 2.9):** `ISecurityEventLog` writes `audit.security_events` (kind, outcome code,
user id, tenant id when there is one, IP, user agent, correlation id) on its own short transaction: login succeeded and
failed, refresh-token reuse, demo sandbox created and deleted. Append-only and write-only for `hos_app` (INSERT only;
no SELECT, UPDATE, DELETE); forced RLS whose policy also admits rows without a tenant when no tenant context is set; read
by `hos_platform` (the platform admin screen comes later). No e-mail address is stored for unknown accounts.
Impersonation and exports get their events when those features exist.

**Framing (task 2.10):** the staff app may be framed by its own origin only (`X-Frame-Options: SAMEORIGIN`,
`Content-Security-Policy: frame-ancestors 'self'`): the demo shell shows it in panels; no other site can frame it.
