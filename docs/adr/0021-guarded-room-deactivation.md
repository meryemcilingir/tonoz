# 0021. Guarded room deactivation, orchestrated by FrontDesk

- Status: Accepted (owner, 2026-12-23: "when a room is deactivated … its open housekeeping tasks are cancelled …, open
  maintenance work orders are NOT cancelled …, deactivation is refused … if the room has an in-house guest or a future
  room assignment"; "FrontDesk orchestrates"; "keep the permission as room setup and the API path unchanged")
- Date: 2026-12-23
- Amends: [ADR-0016](0016-stay-lifecycle-operations-are-atomic.md) (one more synchronous write across modules)

## Context
`DELETE /api/rooms/{id}` deactivated a room (soft delete) in PropertySetup with no questions asked. A room could leave
the inventory with a guest sleeping in it or with guests booked into it for next week, and its open cleaning tasks
stayed on the housekeepers' phones for a room that no longer existed (seen when a failed E2E left a task behind).

The facts the guard needs live elsewhere: in-house stays in FrontDesk, room segments in Reservations. Both depend on
PropertySetup (modules.md §3), so PropertySetup cannot ask them — the architecture tests reject that cycle. And a guard
that only reads is not enough: a room assignment and a deactivation of the same room, sent at the same moment, can each
pass their own check (the assignment reads the room active, the deactivation finds no segment) and leave a guest booked
into a room that is gone.

## Decision
**FrontDesk owns the guarded deactivation**, on the unchanged path and permission: `DELETE /api/rooms/{id}`,
`property.setup.manage` (who may deactivate rooms does not change because the code moved). In one unit of work:

1. `IPropertySetupApi.LockRoomAsync(…, exclusive: true)` — `SELECT … FOR UPDATE` on the room row.
2. An in-house stay in the room → `409 frontdesk.room_has_guest` ("A guest is staying in this room. Check them out or
   move them to another room before deactivating it.").
3. `IReservationsApi.IsRoomAssignedFromAsync(room, businessDate)` — an active segment for tonight or later →
   `409 frontdesk.room_has_bookings` ("Guests are booked into this room. Move their reservations to another room
   before deactivating it.").
4. `IPropertySetupApi.DeactivateRoomAsync` — the room becomes inactive and `property.room-changed` (`isActive: false`)
   is written to the outbox.

**Every room assignment takes a shared lock on the room** (`LockRoomAsync(…, exclusive: false)`, `FOR SHARE`) in
`RoomAssignments.AssignAsync` — the one path for booking assignments, walk-ins and room moves — and reads `IsActive`
under it. Assignments of the same room do not block each other; an assignment and a deactivation are serialised, so
exactly one of them wins (rule M6, break attempt `M6_parallel_assignment_and_deactivation_of_one_room_never_both_succeed`).

`PUT /api/rooms/{id}` can no longer deactivate (`422 property.room_deactivate_with_delete`); it only brings an inactive
room back. Otherwise the guard could be bypassed.

**Consequences in other modules follow from `property.room-changed`** (eventual, M7):
- Housekeeping cancels the room's unfinished tasks (open, assigned, in progress, deferred) — never deletes them — and
  records each in `housekeeping.task_cancellations` (`[Audited]`, reason `room deactivated`, previous status); the
  housekeeping lists get the `tasks-changed` hint.
- Maintenance does not cancel work orders: the physical repair may still be needed. They stay visible with
  `roomInactive: true`, shown as a "Room inactive" marker on the card and the detail.

## Consequences
- + No guest can be left in, or booked into, a room that left the inventory — enforced in the database, not by timing.
- + Module graph unchanged: FrontDesk → PropertySetup and FrontDesk → Reservations already exist. PropertySetup gains a
  contract write (`DeactivateRoomAsync`) that only FrontDesk calls, inside its unit of work (like ADR-0016's writes).
- + The frontend did not change: same path, same permission, same 204. The E2E helper `releaseOwnRooms` now frees a
  test's rooms (checks out guests, unassigns bookings a failed test left) before deactivating them and expects 204 —
  before, a refused cleanup would silently leave rooms on the shared hotel's board.
- − A migration that changes a cloned table means a new demo template snapshot (`deploy/demo/demo-templates.json.gz`,
  Demo templates workflow) — done here for `housekeeping.task_cancellations`.
- − Room setup is split across two modules: create/update/list in PropertySetup, deactivate in FrontDesk. The rooms
  endpoint group is mapped by both (tag `Rooms`), documented in both module docs.
- − Every assignment takes a row lock on the room. It is held only for the assignment's transaction and blocks nothing
  but a concurrent deactivation of the same room.
- − A room with a guest booked months ahead cannot be deactivated until the booking moves. That is the intent: the front
  desk decides where the guest goes, the system never silently reassigns (as M2).

## Alternatives considered
- **A guard interface in PropertySetup.Contracts implemented by FrontDesk and Reservations** (dependency inversion):
  rejected. The endpoint would stay in PropertySetup, but at run time the dependency points backwards and the
  architecture graph would not show it — harder to explain than an orchestrator.
- **PropertySetup keeps an event-fed copy of occupancy and assignments**: rejected. The copy lags by the outbox delay,
  so the parallel break attempt could pass both sides.
- **Cancel or reassign the bookings automatically**: rejected (owner): the guard refuses; people move the guests.
