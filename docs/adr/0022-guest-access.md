# 0022. Guest access: stay-bound secrets in FrontDesk, tenant lookup through the platform role, short guest JWTs

- Status: Accepted
- Date: 2026-12-24

## Context
Task 3.1 (rules G1–G4) gives guests access to the guest app without an account: a QR shown at check-in, or the static
QR in the room plus the guest's last name. Three things make this different from staff sign-in:

- A scanned secret arrives **before any tenant is known**, but every table that could resolve it has forced RLS.
- The secret is bound to a **stay**, and must stop working the moment the stay ends (G1) — not after an event has been
  processed.
- The static room code is printed on a card in a room many guests pass through. It must not be guessable, not be
  derivable from the room or property, and not be readable from the database; possessing it must never be enough.

modules.md placed guest access tokens in Identity. Identity would then need FrontDesk's stays synchronously (is the
stay in house? which stay is in this room now?), but FrontDesk → Housekeeping → Identity already exists, so
Identity → FrontDesk would close a cycle in the synchronous dependency graph (modules.md §2, architecture test).

## Decision
1. **FrontDesk owns guest access** (owner of the stay). Tables `frontdesk.guest_access_tokens` and
   `frontdesk.guest_verification_failures`, both tenant tables with forced RLS. Identity keeps users, sessions and
   staff tokens. FrontDesk asks Reservations whether a last name matches the booker (a yes/no query; no name leaves
   Reservations) and PropertySetup which room a code belongs to.
2. **Secrets.** A guest access token is 256 random bits (base64url); a static room code is **128 random bits**
   (base64url), never derived from the room, its number or the property. Both are stored **only as SHA-256**; the
   database never holds a usable value. A room code is shown once, when the room is created or its code is rotated
   (`POST /api/rooms/{id}/qr-code`, `property.setup.manage`), which invalidates the old card.
3. **Tenant lookup through the platform role (owner decision).** `hos_platform` gets a **column-level** `SELECT` on
   exactly `(token_hash, tenant_id, property_id)` of `frontdesk.guest_access_tokens` and
   `(static_qr_code_hash, tenant_id, property_id)` of `property.rooms` — the ADR-0014 pattern. The building block
   `TenantLocator` runs the lookup for a module that registered the table, returns the tenant/property pair only, and
   sets the scope's tenant context; everything after that — the token row, the stay, the surname check — runs as
   `hos_app` under forced RLS in that tenant. Modules never touch `PlatformDataSource` themselves (architecture test
   unchanged); a test pins the registered locators and the column grants.
4. **Guest JWT (owner decision).** `POST /api/guest/sessions` exchanges a token for a **15-minute JWT** with its own
   audience (`<Auth:Jwt:Audience>-guest`) and the claims `typ=guest`, `gat` (token id), `stay`, `tid`, `pid` — no `sub`.
   The room path (`POST /api/guest/room-entry/verifications`) first mints a device token (channel `RoomQrVerified`)
   and answers it together with the JWT. **Authentication is chosen by path:** `/api/guest/**` and `/hubs/guest`
   accept only the guest scheme, every other path only the staff scheme, so neither token works on the other surface.
   Guest endpoints declare a fixed **guest capability** (security-and-authorization.md §5) instead of a permission;
   each request checks in FrontDesk that the token is not revoked or expired and that the stay is in house.
5. **Revocation.** Check-out revokes all tokens of the stay **in the check-out transaction** (G1); reception can revoke
   them at any time (lost phone, `DELETE /api/stays/{id}/guest-access`). A room move keeps the stay and its tokens; the
   room path resolves the stay that is in the room now (G3). The previous guest's tokens and printed check-in QR are
   dead after their check-out; the next guest of the room must pass the surname check for their own stay.
6. **Throttling (G4).** Per client IP, fixed windows on the guest entry endpoints. Per room, failed verifications are
   stored; five within 15 minutes lock that room's verification for 15 minutes (429 `guest.verification_throttled`
   with `Retry-After`, even for the correct name), so a distributed attempt across many IPs gets no further. The lock
   covers the room-QR path only; the check-in QR and devices verified before keep working (tested). Reception can
   release the lock of the room an in-house stay is in (`DELETE /api/stays/{id}/guest-verification-lock`,
   `stays.check-in`; owner follow-up, 2026-12-24): an audited `GuestVerificationRelease`, after which earlier failures
   stop counting.
7. **Secrets stay out of logs.** QR URLs carry the secret in the fragment (`/enter#t=…`, `/room#c=…`), which browsers
   never send to a server or in a `Referer`; the app posts it in a body. SignalR's `access_token` query parameter is
   redacted from request logs and traces (tested). The guest app keeps its device token in `localStorage`, accepted
   only together with a strict CSP (no inline or third-party scripts; tested with the guest app shell, task 3.2).

8. **One check-in QR at a time (owner, 2026-12-24, follow-up).** The staff app opens the QR dialog by itself at the end
   of a successful check-in or walk-in, which mints the token then. Showing the QR again later revokes the stay's
   previous check-in QR (reason `Replaced`), so a code left on the desk or on a screen stops working when a new one is
   shown. Devices verified through the room QR keep their tokens (at most 10, an 11th replaces the oldest); the 409
   `guest.too_many_tokens` of the first version is gone.

## Consequences
- + Check-out and revocation commit together: there is no window in which a departed guest's token still works.
- + RLS stays the second layer for guests: the platform role can read three columns, never a stay, a name or a token.
- + A guest JWT is rejected by every staff endpoint and a staff JWT by every guest endpoint, by construction.
- + The database never holds a usable token or room code; a leaked backup cannot open a guest session.
- − Rule F2 changes: the guest token is no longer issued by a consumer of `stay-checked-in` — a hashed token could not
  be shown afterwards. The desk mints one on demand (shown once as a QR); business-rules.md F2 and modules.md updated.
- − One extra read per guest request (token and stay); guests make few requests.
- − Whoever holds a room code (it hangs in the room) can lock that room's verification for 15 minutes; the check-in QR
  and the desk still work. Accepted.
- − Existing room codes are migrated to their hashes; their raw values are not shown anywhere, so cards are printed
  after a rotation.

## Alternatives considered
- **Guest access in Identity** (modules.md before): needs a synchronous Identity → FrontDesk edge (cycle) or an
  event-fed copy of the stays, which leaves a token alive until the check-out event is processed.
- **`SECURITY DEFINER` lookup functions**: the access rule moves into SQL; one more definer function per lookup to
  harden and catalogue.
- **A global lookup table without RLS**: tenant-owned rows outside RLS.
- **The opaque token on every request**: the cross-tenant lookup runs on every call instead of on the rate-limited
  exchange, and SignalR needs its own scheme.
- **Room codes stored in clear** (as before 3.1): anyone with read access to the database could open any room's
  verification form, and codes could be enumerated from a backup.
