# 0016. Stay lifecycle operations are atomic across FrontDesk, Reservations and Billing

- Status: Accepted
- Date: 2026-12-13
- Supersedes: [ADR-0004](0004-cross-module-transaction-exceptions.md)
- Amended by: [ADR-0020](0020-check-out-releases-nights-atomically.md) — `CheckOut` also enlists Reservations (F7);
  [ADR-0021](0021-guarded-room-deactivation.md) — `DeactivateRoom` (FrontDesk → Reservations query, PropertySetup write)

## Context
ADR-0004 allowed exactly two cross-module transactions: `CheckOut` (FrontDesk + Billing) and `MoveRoom` (FrontDesk +
Reservations). Phase 1 showed that the rules of the front desk need more: check-in must turn the reservation `InHouse`
in the same moment the stay exists (F2); a walk-in creates the reservation, takes the last room, assigns it and checks
the guest in "in one command" (F3); an extension consumes inventory and extends the room assignment together with the
stay (F4). All of them write Reservations state from a FrontDesk command, with a guest standing at the desk.

## Decision
**Stay lifecycle operations are atomic.** `CheckIn`, `WalkIn`, `ExtendStay`, `MoveRoom` and `CheckOut` each run in one
database transaction that spans the modules they change:

| Operation | Modules | Invariants that must never disagree |
|---|---|---|
| `CheckIn` | FrontDesk → Reservations | stay exists ⇔ reservation `InHouse` (F1, F2) |
| `WalkIn` | FrontDesk → Reservations | reservation, inventory (R1), assignment (R6), stay (F3) |
| `ExtendStay` | FrontDesk → Reservations | inventory for the added nights (R1), assignment (R6), expected departure (F4) |
| `MoveRoom` | FrontDesk → Reservations | assignment segments (R6, R7) ⇔ the stay's room (F5) |
| `CheckOut` | FrontDesk → Billing, Reservations (ADR-0020) | folio closed with balance 0 ⇔ stay checked out (F6); line departed, segment ended, an early leaver's nights released (F7) |
| `DeactivateRoom` (ADR-0021) | FrontDesk → Reservations (query), PropertySetup (write) | no inactive room has an in-house guest or an active segment (M6); the room row lock serialises it with assignments |

- The direction is always **FrontDesk → Reservations** (and **→ Billing** for `CheckOut`) — the existing synchronous
  dependency graph (modules.md §3) does not change.
- The FrontDesk handler owns the unit of work; the other module's part is a **contract method** (`IReservationsApi`,
  `IBillingApi`) that enlists in the same connection and transaction (`DbSession`). Any failure — a business result or an
  exception in either module — rolls back everything. Each operation has a test proving this from both sides.
- Dates are passed explicitly: the FrontDesk business date is a parameter of every such contract method; Reservations
  never derives it on its own for these operations.
- Effects that are not invariants stay eventual (integration events): folio opening after check-in, the reservation's
  `CheckedOut` status and the release of the nights an early check-out leaves (F7) — the latter two moved into
  `CheckOut` with ADR-0020.
- Orchestrated processes (night audit, Concierge, Automation, Simulation) still call public commands as separate,
  idempotent, resumable steps.
- Adding an operation to this list requires a new ADR.

## Consequences
- + What the receptionist sees is always consistent: no checked-in guest with a cancellable reservation, no walk-in
  that sold a room twice, no extension without inventory.
- + The list is still explicit, small and reviewable; every entry has a two-sided rollback test.
- − FrontDesk is coupled at the transaction level with Reservations (and Billing at check-out); extracting either into a
  service would need sagas for these five operations.
- − Contract methods that write are a narrow exception to "synchronous calls are queries".

## Alternatives considered
- **Keep ADR-0004 and use events/orchestration** for check-in, walk-in and extension: rejected. Between the stay and the
  reservation status a reservation that is already checked in can still be cancelled — its room is released and
  **re-sold while the guest sleeps in it**. A walk-in built from separate steps can take the last room in step one and
  fail later, or two desks can run it concurrently and **oversell**; compensation leaves visible half-done states at the
  desk.
- **Merge FrontDesk and Reservations into one module**: rejected. A reservation (future commitment, sales, rates,
  inventory) and a stay (physical presence, night audit) have different lifecycles, users and rules — the industry
  splits them the same way. Merging would make the largest module of the system and blur both models; the coupling
  is limited to five named operations instead.
- **Free cross-module transactions**: rejected, as in ADR-0004 — boundaries would erode silently.
