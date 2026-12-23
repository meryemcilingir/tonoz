# 0020. Check-out releases an early leaver's nights in its own transaction

- Status: Accepted (owner, 2026-12-23: "if inventory release can be made part of the atomic check-out, do that")
- Date: 2026-12-23
- Amends: [ADR-0016](0016-stay-lifecycle-operations-are-atomic.md)

## Context
ADR-0016 made check-out atomic across FrontDesk and Billing and left the Reservations side eventual: on
`frontdesk.stay-checked-out` Reservations departed the line, ended its room segment and, for an early departure,
released the remaining nights (F7). Between the check-out's commit and that consumer, the room's nights were still sold
and its segment still held the room. A receptionist who checks a guest out early and at once books the freed night, or
walks a new guest into the same room, got `422 reservations.no_availability` or `reservations.room_already_assigned`
for a room that was visibly empty. The staff E2E flow F-2 hit exactly this on CI (book right after a check-out → 422).

## Decision
**`CheckOut` spans FrontDesk → Billing and Reservations.** Its Reservations part is the contract method
`IReservationsApi.CheckOutAsync(reservationId, lineId, businessDate)`, enlisted in the check-out's unit of work like
the other ADR-0016 operations: the line departs on FrontDesk's business date, its room segment ends there, the nights
of an early departure are released (F7), and the reservation is `CheckedOut` when every line has.

- The direction is unchanged (FrontDesk → Reservations already exists for check-in, walk-in, extension and room move).
- A release cannot break a business rule; the only way it fails is contention on the inventory rows outlasting the
  retries of R1's optimistic concurrency. Then nothing changes and the desk gets `409 reservations.inventory_busy`
  ("Availability is updating. Try again in a moment.").
- The `stay-checked-out` consumer in Reservations stays as an idempotent fallback (events written before this change):
  it runs the same `LineCheckOut` and finds the line already departed.
- Housekeeping, guest access, Insights and the other consumers of `stay-checked-out` stay eventual: none of them is an
  invariant the desk acts on in the same breath.

## Consequences
- + What the desk sees is what it can sell: the response of a check-out means the room and its nights are free.
- + One fewer eventual gap in the front office; the F-2 E2E no longer needs to poll for the release.
- + Two-sided rollback, as ADR-0016 requires: a fault in Reservations leaves the stay in house, the folio open and the
  nights sold (`ADR0020_check_out_failing_in_Reservations_…`); faults in FrontDesk and Billing as before.
- − A check-out now writes inventory rows, so it can contend with bookings of the same room type and nights. The R1
  retry loop absorbs ordinary contention; the rare give-up is a clear 409, not a wrong state.
- − The transaction is a little longer (one reservation, its segments and up to the remaining nights' inventory rows).

## Alternatives considered
- **Keep the release eventual and tell the desk to wait** ("Availability is updating, try again in a moment" on the
  422): rejected. The gap is short but real at the busiest moment of the desk, the message would show for a room the
  receptionist just emptied, and every client (UI, E2E, automation) would need retry logic for a state the server can
  simply make consistent.
- **Release synchronously but leave the segment and the reservation status eventual**: rejected. A walk-in into the
  same room would still fail on the segment (R6), and the reservation would briefly be in house without a stay.
