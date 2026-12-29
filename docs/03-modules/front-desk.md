# FrontDesk Module

Status: In progress (tasks 1.8–1.12 done) · Schema: `frontdesk` · Owner docs: `modules.md` row #5 · First release: v0.1

## 1. Purpose
Source of truth for stays, check-in/out, walk-in, extension, room move, no-show handling in the night audit, the
**business date** and the **occupancy dimension** of rooms (ADR-0005). It does **not** own folio entries (Billing),
reservations or inventory (Reservations).

All rows are tenant- and property-scoped (forced RLS, EF tenant filters); features work on the property selected in the
session (403 `tenant.property_context_missing` without one).

## 2. Aggregates and key entities
| Entity | Invariants |
|---|---|
| **BusinessDay** (one per property) | Starts at the property's local calendar date when first needed (insert-if-missing); `Open` → `Auditing` → (date + 1) `Open`; moves only through a completed night audit and never backward (F8); `xmin` row version. While `Auditing`, check-in (and later walk-in, check-out) answer 409 `frontdesk.night_audit_running`. |
| **Stay** | One per reservation line (unique `tenant_id, line_id`); `InHouse` → `CheckedOut`; arrival = business date of the check-in; `expected_departure > arrival`; current room; walk-in flag; `xmin`. |
| **RoomOccupancy** | Dimension 1 of the room status: `Vacant`/`Occupied` with the stay; at most one occupied room per stay (unique partial index); a room occupied by another stay cannot be checked into (409 `frontdesk.room_occupied`). |
| **CheckInOverride** | F1: check-in into a room that is not clean/inspected, with the receptionist's reason; `[Audited]` (who, when, why in `audit.audit_logs`). |
| **GuestAccessToken** (task 3.1, ADR-0022) | SHA-256 of a 256-bit random secret (globally unique), bound to one stay; channel `CheckInQr` (shown at the desk, `IssuedBy`) or `RoomQrVerified` (one per verified device); active while not revoked, not expired (30 days hard cap) and the stay in house (G1); at most one active check-in QR per stay (a new one revokes the previous one, `Replaced`) and at most 10 verified devices (an 11th replaces the oldest, `Replaced`). Revoked in the check-out transaction (`CheckedOut`) or by reception (`RevokedByStaff`). |
| **GuestVerificationFailure** | A failed last-name check on a room's static QR: room and time only (no name, no IP). Five within 15 minutes lock that room's verification until the oldest leaves the window (G4), or until reception releases it. |
| **GuestVerificationRelease** (audited) | Reception released a room's lock for the stay in it: room, stay, failures cleared, who, when. Failures up to then stop counting; the failures themselves are kept. |

## 3. Features (vertical slices)
| Feature | Type | Endpoint | Permission | Rules | Release | Status |
|---|---|---|---|---|---|---|
| CheckInGuest | Command, idempotent (E5) | `POST /api/stays` `{reservationId, lineId, overrideReason?}` + `Idempotency-Key` | `stays.check-in` | F1, F2, M4, ADR-0016 | v0.1 | ☑ |
| WalkInGuest | Command, idempotent | `POST /api/stays/walk-in` `{roomId, departure, ratePlanId, adults, children, booker, overrideReason?}` | `stays.check-in` | F3, R1, R6, R9, M4, F1, ADR-0016 | v0.1 | ☑ |
| ExtendStay | Command | `POST /api/stays/{id}/extension` `{departure}` | `stays.extend` | F4, R1, R6, ADR-0016 | v0.1 | ☑ |
| MoveRoom | Command | `POST /api/stays/{id}/room-move` `{roomId, reason, allowTypeChange, overrideReason?}` | `stays.move` | F5, R6, R7, M4, F1, ADR-0016 | v0.1 | ☑ |
| CheckOutGuest | Command, idempotent | `POST /api/stays/{id}/check-out` + `Idempotency-Key` | `stays.check-out` | F6, F7, ADR-0016 | v0.1 | ☑ |
| StartNightAudit / ResumeNightAudit / GetNightAudit | Orchestrator + commands | `POST /api/night-audits`, `POST /api/night-audits/{id}/resume`, `GET /api/night-audits/{id}` | `night-audit.run` | F8, F9, F10, B3 | v0.1 | ☑ |
| GetStay | Query | `GET /api/stays/{id}` | `reservations.view` | — | v0.1 | ☑ |
| ListInHouseStays | Query | `GET /api/stays?departure` (in-house stays, optionally only those due out on the date; by room number) | `reservations.view` | — | v0.1 | ☑ |
| GetBusinessDay | Query | `GET /api/business-day` | `reservations.view` | F8 | v0.1 | ☑ |
| DeactivateRoom | Command | `DELETE /api/rooms/{id}` (room setup's path; 204, 404, 409 `frontdesk.room_has_guest` / `room_has_bookings`) | `property.setup.manage` | M6, M7, ADR-0021 | v0.1 | ☑ |

**Check-in** (atomic stay operation, ADR-0016): open business day (else 409/422) → readiness of the line's assigned room:
**M4** out of order / out of service → 422 `frontdesk.room_out_of_service` (no override); **F1** dirty or cleaning →
422 `frontdesk.room_not_ready` unless `overrideReason` is given, then the override is recorded and audited →
`IReservationsApi.CheckInAsync(reservation, line, businessDate)` (Reservations: confirmed or in house, arrival = business
date, active assignment for the night → `InHouse`) → stay, occupancy, events. Everything is one transaction: a failure in
FrontDesk rolls back the reservation status, a failure in Reservations leaves no stay and no occupied room (tested by
fault injection from both sides).

**Walk-in** (F3): readiness of the chosen room (M4, F1) → `IReservationsApi.CreateWalkInAsync(…, businessDate)`: books the room's type from the business date (`WalkIn` source, R1 with retries, R9, BAR or another sellable plan), assigns that room (R6) and puts the reservation in house → stay. One transaction (ADR-0016): no reservation, inventory or assignment survives a failure in FrontDesk, no stay survives one in Reservations.

**Extension** (F4): `IReservationsApi.ExtendStayAsync(…, newDeparture, businessDate)`: one-room, in-house reservations only in v0.1 (`reservations.extension_multi_line`); added nights priced at the line's plan (existing nights keep their snapshot, R3), consumed (R1), the room's segment extended (R6). **If the room is taken for the added nights nothing changes** and the answer is `200 {extended: false, proposedRooms}` — free rooms of the type for the rest of the stay — so the desk can move the guest first (F4: "proposes a room move instead of failing silently").

**Room move** (F5): target room readiness (M4, F1) → `IReservationsApi.MoveRoomAsync(…, businessDate)`: the current segment ends on the business date (cancelled when it started that day), a new segment starts there on the target room until departure (R6; R7 with `allowTypeChange`, inventory stays on the booked type) → stay room, occupancy of both rooms (old vacant first, then new occupied) and `frontdesk.stay-room-moved`. Housekeeping sets the old room dirty from that event (2.1).

**Check-out** (F6): open business day → in-house stay → `IBillingApi.CloseFolioForCheckOutAsync` (balance must be 0, else 422 `billing.balance_not_zero`; a folio still in flight is opened empty and closed) → stay `CheckedOut` on the business date, room vacant, `frontdesk.stay-checked-out` with `early` (business date < expected departure). Then `IReservationsApi.CheckOutAsync` (ADR-0020): the line departs, its room segment ends and, for an early departure, **the remaining nights are released (F7)** — 409 `reservations.inventory_busy` only if inventory contention outlasts the R1 retries. One transaction (ADR-0016): a failure in FrontDesk leaves the folio open, one in Billing or Reservations leaves the stay in house. Eventual effects (event): Housekeeping (2.1) sets the room dirty and creates the departure task.

**Night audit** (F9, minimal; messaging-and-consistency.md §1): an orchestrator (`NightAuditRunner`) runs five persisted steps, **each a command in its own DI scope and transaction** with the caller's tenant, property and correlation:
1. `LockBusinessDay` — `Open → Auditing` with the row version (a concurrent second start loses: 409 `frontdesk.night_audit_running`); refused when the business date is ahead of the property's calendar date (422 `frontdesk.night_audit_too_early`); creates the run (unique per property and date).
2. `MarkNoShows` — `IReservationsApi.MarkNoShowsAsync(businessDate)` (public orchestrated command): confirmed reservations arriving on or before that date become `NoShow`, inventory and rooms are released, the penalty from the snapshot policy is recorded (F10), `reservations.reservation-no-show`.
3. `PostRoomCharges` — `frontdesk.room-charge-due` for every in-house stay with a night on that date, at the snapshot price (`GetNightPricesAsync`); a marker per (stay, date) is written in the same transaction (idempotent in FrontDesk); Billing posts each charge once (source `RoomCharge` + `stay:date`, unique — B3).
4. `SnapshotDailyFigures` — occupied rooms, arrivals, departures, no-shows, charges, room revenue per business date (`frontdesk.daily_figures`, replaced on re-run).
5. `AdvanceBusinessDate` — date + 1, `Open` (F8: only forward, only here); `frontdesk.business-date-advanced`, `frontdesk.night-audit-completed`.

A failing step rolls back its own work, is recorded as `Failed` and stops the run; the business day stays `Auditing` (check-ins, walk-ins, check-outs and a second start answer 409). `resume` runs the steps that are not completed; a completed run is left as it is (re-running is a no-op).

**Room deactivation** (ADR-0021, owner 2026-12-23): FrontDesk owns the guarded `DELETE /api/rooms/{id}` — same path and
permission as before, so the Settings screens did not change (the E2E `releaseOwnRooms` frees a test's rooms first). One transaction: lock the room row
(`IPropertySetupApi.LockRoomAsync`, `FOR UPDATE`) → an in-house stay in the room → 409 `frontdesk.room_has_guest` →
an active segment tonight or later (`IReservationsApi.IsRoomAssignedFromAsync`) → 409 `frontdesk.room_has_bookings` →
`IPropertySetupApi.DeactivateRoomAsync` (room inactive, `property.room-changed`). Every assignment holds a shared lock
on the room, so the two never both pass (M6). An inactive room answers 204 again.

**Room readiness port** (`IRoomReadiness`): the operational (Maintenance) and cleanliness (Housekeeping) dimensions are
queried synchronously (ADR-0005). `ModuleRoomReadiness` asks `IHousekeepingApi.GetCleanlinessAsync` in the caller's unit
of work (task 2.1, sync dependency FrontDesk → Housekeeping); a room Housekeeping has no record of is "unknown" (no
warning). The operational dimension comes from `IMaintenanceApi.GetOperationalStateAsync(…, businessDate)` (task 2.3,
FrontDesk → Maintenance): a period covering the business date blocks the check-in (M4). Module tests keep the fake port.

**Guest access** (task 3.1, ADR-0022, G1–G4):
| Feature | Endpoint | Access | Notes |
|---|---|---|---|
| `IssueGuestAccess` | `POST /api/stays/{id}/guest-access` | `stays.check-in` | In-house stay → `{ url, qrSvg, expiresAt }` (`/enter#t=<token>`, QRCoder SVG), `no-store`; each call a new token that revokes the stay's previous check-in QR (verified devices stay) |
| `RevokeGuestAccess` | `DELETE /api/stays/{id}/guest-access` | `stays.check-in` | Revokes every active token of the stay; 204, idempotent |
| `ReleaseGuestVerificationLock` | `DELETE /api/stays/{id}/guest-verification-lock` | `stays.check-in` | In-house stay → releases the G4 lock of its current room (audited `GuestVerificationRelease` when there were failures in the window); 204, idempotent |
| `StartGuestSession` | `POST /api/guest/sessions` `{ token }` | anonymous, `guest-sessions` per-IP limit | `TenantLocator` (`frontdesk.guest-access-token`) → token active + stay in house under RLS → `{ accessToken, accessTokenExpiresAt, deviceToken: null }`; else 401 `guest.access_invalid` |
| `GetGuestRoomEntry` | `POST /api/guest/room-entry` `{ roomCode }` | anonymous, `guest-room-entries` | PropertySetup's `IRoomQrCodeLocator` → `{ status: "verify" \| "no-stay" }`; unknown code 404 `guest.room_unknown` |
| `VerifyRoomGuest` | `POST /api/guest/room-entry/verifications` `{ roomCode, lastName }` | anonymous, `guest-room-entries` | Per-room lock (429 `guest.verification_throttled` + `Retry-After`) → in-house stay of the room **now** (G3) or 422 `guest.no_stay_in_room` → `IReservationsApi.BookerLastNameMatchesAsync` (yes/no; case, accents, spaces, hyphens, apostrophes ignored) → failure recorded, 401 `guest.verification_failed` (outcome pattern, ADR-0013 §6) or a new `RoomQrVerified` token as `deviceToken` + guest JWT |
| `GetGuestStay` | `GET /api/guest/stay` | `guest.stay.view` | `{ roomNumber, arrival, expectedDeparture }` of the JWT's stay |
| `IsGuestAccessActive` | — (every guest request, `IGuestAccessValidator`) | — | Token id + stay + **property** of the JWT, not revoked, not expired, stay in house |

Check-out revokes the stay's tokens in its own transaction (G1). The static room code belongs to PropertySetup (rotation
`POST /api/rooms/{id}/qr-code`). Staff app: **Guest QR** (dialog with the QR as an image) and **End guest access** on
the stay page.

## 4. Contracts exposed (`FrontDesk.Contracts`)
- Integration events only (below). Queries for GuestServices and Dining (active stay lookup) follow in v0.2.

Sync dependencies: `Reservations.Contracts` (`IReservationsApi`; writes only in ADR-0016 operations), `Billing.Contracts` (`IBillingApi`, check-out only), `PropertySetup.Contracts`
(settings for the first business date, room numbers).

## 5. Events
- Published (outbox `frontdesk.outbox_messages`): `frontdesk.business-day-started` (once, in the unit of work that first opens the property's business day at its local date), `frontdesk.room-charge-due`, `frontdesk.business-date-advanced`, `frontdesk.night-audit-completed` (task 1.12), `frontdesk.stay-checked-out` (stay, reservation, line, room, business date, expected departure, early), `frontdesk.stay-extended` (stay, room, previous and new departure), `frontdesk.stay-room-moved` (stay, from, to, business date, reason), `frontdesk.stay-checked-in` (stay, reservation, line, room, `guestIds` empty until Guests, vip, business date, expected departure, walk-in), `frontdesk.room-occupancy-changed`.
- Consumed: none yet. Billing opens the folio from `stay-checked-in` (task 1.10); Insights follows in 2.5.

## 6. Realtime
None yet (board updates come with Insights, 2.5).

## 7. Data
`frontdesk.business_days` (PK `property_id`), `frontdesk.stays` (unique `tenant_id, line_id`), `frontdesk.room_occupancy`
(PK `tenant_id, room_id`; unique partial `tenant_id, stay_id`), `frontdesk.check_in_overrides`, `frontdesk.night_audit_runs` (unique `tenant_id, property_id, business_date`) with `night_audit_steps`, `frontdesk.room_charges_emitted` (PK `tenant_id, stay_id, business_date`), `frontdesk.daily_figures`, `frontdesk.guest_access_tokens` (unique `token_hash`; `hos_platform` may read only `token_hash, tenant_id, property_id`, ADR-0022) `frontdesk.guest_verification_failures` (task 3.1) and `frontdesk.guest_verification_releases`, outbox. Migration:
`dotnet ef migrations add <Name> --project src/Modules/FrontDesk/HospitalityOS.Modules.FrontDesk --startup-project src/Modules/FrontDesk/HospitalityOS.Modules.FrontDesk --output-dir Infrastructure/Migrations`.

## 8. Tests
`HospitalityOS.Modules.FrontDesk.Tests` (HTTP, Testcontainers; a second API instance with a fake readiness port):
- F2 check-in: stay `InHouse`, reservation `InHouse`, room occupied, business date = local date, events.
- F1: second check-in of a line 409, arrival tomorrow 422, no room 422, cancelled reservation 422.
- **ADR-0016 rollback**: fault injected on `frontdesk.stays` INSERT → reservation stays `Confirmed` (and the retry succeeds); fault on `reservations.reservations` UPDATE → no stay, no occupied room, no event.
- **M4** (fake: out of order / out of service) → 422 even with a reason; **F1** (fake: dirty) → 422 without reason, 201 with reason and an audit entry containing the state and the reason.
- HKS 403. Tenant isolation suite: B's stay id in routes and bodies.
- Walk-in, extension, room move (`StayOperationTests`): F3 happy path; R6 (assigned room) and R1 (type sold out) — the failed walk-in leaves inventory unchanged; M4 with the fake; F4 extension consumes, prices (300 total) and extends the segment; F4 taken room → `extended: false` with the two free rooms, nothing changed; F4 no inventory → 422; F5 move: one active segment on the new room from today, occupancy swapped, event; R6 taken target 409, R7 other type 422, recorded upgrade 200 with inventory on DBL.
- **ADR-0016 rollback for walk-in, extension and room move from both sides**: fault on `frontdesk.stays` INSERT/UPDATE → no reservation/assignment/inventory change survives; fault on `reservations.room_assignments` INSERT/UPDATE → stay and occupancy unchanged.
- Deliberate break: not ending the old segment on a move fails the move test.
- Night audit (`NightAuditTests`): **F9** full run — all steps completed, date + 1, the no-show released and charged its first night (F10), tonight's room charge on the in-house folio (100), completion event with figures, and Reservations' copy makes the audited day "in the past" for availability; **F8** a second audit of the next day waits for the calendar (422); **resume** — a fault on step 4 leaves steps 1–3 completed and the run `Failed`, a second start and a walk-in answer 409 `night_audit_running`, step 3's bookkeeping is wiped to force a second emission, `resume` completes the run and **each room charge is posted once (B3)** although two `room-charge-due` events were processed; resuming a completed run changes nothing; REC 403 (the template does not grant `night-audit.run`). Deliberate break: without Billing's source check and unique index the charge is posted twice.
- Check-out (`CheckOutTests`): F6 balance ≠ 0 → 422, stay and folio unchanged; paid stay → checked out, folio closed and rejecting postings, room vacant, events; **F7** early departure (3-night stay left on day 1) → reservation `CheckedOut`, segment ended, all three nights released, read right after the response; check-out of a sold-out type then an immediate booking for the same night → 201; check-out then an immediate walk-in into the same room → 201; **ADR-0020 rollback** — fault on `reservations.reservations` UPDATE → stay in house, folio open, nights still sold, no `stay-checked-out`; **ADR-0016 rollback** — fault on `frontdesk.stays` UPDATE → folio still open and no `folio-closed`; fault on `billing.folios` UPDATE → stay in house, room occupied; HKS 403. Deliberate break: closing without the balance check fails the F6 test.
- Deliberate break: letting a reason bypass M4 fails both M4 cases.
- Guest access (`GuestAccessTests`, task 3.1): G2a QR → session → own stay, token stored only as its hash, HK 403, unknown stay 404; **G1** check-out → the still-unexpired JWT answers 401 `guest.access_ended` and the token 401 at once (no outbox wait), reason `CheckedOut`; reception revocation; expired token; G2b room QR + "celik ozturk" for "Çelik-Öztürk" → device token that exchanges again; wrong surname 401, recorded without the name; empty room → `no-stay` / 422; rotated, unknown and oversized codes → 404; codes are 22-character base64url of 16 bytes, distinct, stored as SHA-256, absent from rows and audit log, old `static_qr_code` column gone; **G3** room move keeps tokens, the old room's QR finds nobody, the new one finds the stay; a new check-in QR revokes the previous one (its token and the JWT behind it end at once, reason `Replaced`) while a verified device keeps working. **Break attempts:** the next guest of the room — the left-behind check-in QR and the previous guest's device token are dead, the previous surname fails, the new surname opens only the new stay; brute force — five wrong names lock the room even for the right name (429, `Retry-After` ≤ 900 s) and the lock ends after the window (fake clock); per-IP limit on both entry endpoints (4th request 429); a guest of tenant B presenting A's token is refused, correctly signed JWTs pairing A's token with B's tenant or another property of A get 401 while the genuine pairing works; guest JWT on staff endpoints and staff JWT on guest endpoints → 401; tampered tokens and JWTs → 401.
- Room deactivation (`RoomDeactivationTests`, ADR-0021): **M6** in-house guest → 409 `room_has_guest`, room active, no event; future assignment → 409 `room_has_bookings`, after moving the booking → 204; after check-out → 204 and a second `DELETE` → 204 with one event; receptionist 403, unknown room 404; `PUT` with `isActive: false` → 422 `property.room_deactivate_with_delete`, the booking keeps its room. **Break attempt**: 12 rounds of an assignment and a deactivation of the same room sent at once — exactly one wins each round (`room_has_bookings` or `reservations.room_inactive`), and no active segment holds an inactive room.

## 9. Open issues / decisions
- Guests: `guestIds` empty, no guest name on the stay (the reservation holds the booker, personal data).
