# Maintenance Module

Status: In progress (tasks 2.3, 2.4, 3.10 done) · Schema: `maintenance` · Owner docs: `modules.md` row #9 · First release: v0.1 (basic)

## 1. Purpose
Source of truth for work orders and the **operational dimension** of every room (ADR-0005): out-of-order (OOO) and
out-of-service (OOS) periods with reason and dates. It does not own inventory numbers: Reservations reacts to its events
(M1–M3, M5). FrontDesk asks it synchronously whether a room can be checked into (M4).

## 2. Aggregates and key entities
| Entity | Invariants |
|---|---|
| **WorkOrder** | Room or free-text location; category `Hvac/Plumbing/Electrical/Furniture/Other`, priority `Low/Normal/High/Urgent`; `Open → Assigned` (supervisor, `workorders.assign`) `→ InProgress → Completed` by the assignee — or a supervisor acting for them (matrix: TEC ◐ own, MTS ●), else 403 `maintenance.not_your_work_order`. `OnHold`/`Cancelled` and photos come later (v0.2). **M7** (ADR-0021, owner 2026-12-23): deactivating the room does not cancel its work orders — the repair may still be needed; responses carry `roomInactive` (from `IPropertySetupApi.GetRoomsAsync`), shown as a "Room inactive" marker (icon + words) on the card and the detail. **Completing a work order never returns the room to service** (owner, 2026-12-13): that is the explicit M5 step; the reminder to MTS is task 2.7. |
| **WorkOrderPhoto** (task 3.10, ADR-0029) | Re-encoded JPEG under `tenants/{tid}/properties/{pid}/maintenance/work-orders/{id}/{photoId}.jpg` (T5); at most six per work order (counted under the work order's row lock, 422 `maintenance.too_many_photos`); never updated (evidence). **Deleted** (owner, 2026-12-26; ADR-0029 §5) only by a manager with `workorders.photos.delete` (GM, MTS) with a reason, or by the retention job 12 months after the work order was completed; each deletion leaves an audited, insert-only **WorkOrderPhotoDeletion** (work order, photo id, `Manual`/`Retention`, reason, who, when — no image, no key). |
| **OperationalPeriod** | State `OutOfOrder`/`OutOfService` for the nights `[from, to)`. **OOO needs `to`** (≤ 730 nights; it reduces inventory); **OOS may be open-ended** (owner, 2026-12-13). Starts on or after the business date (422 `maintenance.period_in_past`). Periods of a room never overlap: checked in the handler (409 `maintenance.period_overlaps`) and guarded by `EXCLUDE USING gist (tenant_id =, room_id =, daterange(from_date, to_date, '[)') &&)` — an open end is an unbounded range. Optional link to a work order. **M5**: return to service on the business date ends the period there (a period that had not started ends at its start); once. |
| **MaintenanceBusinessDate** | Local copy of FrontDesk's business date (from `business-day-started` and `business-date-advanced`), else the property's local date. |

## 3. Features (vertical slices)
| Feature | Type | Endpoint | Permission | Rules | Release | Status |
|---|---|---|---|---|---|---|
| CreateWorkOrder | Command, idempotent | `POST /api/work-orders` `{roomId?, location?, category, priority, description}` | `workorders.create` | — | v0.1 | ☑ |
| ListWorkOrders | Query | `GET /api/work-orders` (open) | `workorders.assign` | — | v0.1 | ☑ |
| ListMyWorkOrders | Query | `GET /api/work-orders/mine` | `workorders.execute` | — | v0.1 | ☑ |
| AssignWorkOrder | Command | `PUT /api/work-orders/{id}/assignee` `{assigneeId}` | `workorders.assign` | — | v0.1 | ☑ |
| StartWorkOrder / CompleteWorkOrder | Command | `POST /api/work-orders/{id}/start`, `…/completion` | `workorders.execute` (+ own, resource check) | — | v0.1 | ☑ |
| ListOperationalPeriods | Query | `GET /api/maintenance/periods` (current and future) | `rooms.set-ooo` | — | v0.1 | ☑ |
| StartOperationalPeriod | Command, idempotent | `POST /api/maintenance/periods` `{roomId, state, from, to?, reason, workOrderId?}` | `rooms.set-ooo` | M1, M3 | v0.1 | ☑ |
| ReturnRoomToService | Command | `POST /api/maintenance/periods/{id}/return-to-service` | `rooms.set-ooo` | M5 | v0.1 | ☑ |
| GetWorkOrder | Query | `GET /api/work-orders/{id}` (the technician's mobile detail; the assignee or a supervisor, else 403 `not_your_work_order`) | `workorders.execute` | — | v0.1 | ☑ |
| ListWorkOrderAssignees | Query | `GET /api/work-orders/assignees` → `[{id, displayName}]` (Identity: holders of `workorders.execute`) | `workorders.assign` | — | v0.1 | ☑ |
| AddWorkOrderPhoto | Command | `POST /api/work-orders/{id}/photos` (body: the image, `image/jpeg|png|webp`) → 201 `{id, url, width, height, uploadedAt}` | `workorders.create` + reporter, assignee or supervisor (else 403 `not_your_work_order`) | Q13, T5 | v0.2 | ☑ (3.10) |
| ListWorkOrderPhotos | Query | `GET /api/work-orders/{id}/photos` → signed URLs (10 minutes) | `workorders.create` + the same check | T5 | v0.2 | ☑ (3.10) |
| DeleteWorkOrderPhoto | Command | `POST /api/work-orders/{id}/photos/{photoId}/deletion` `{reason}` → 204; the file and the row go, a deletion record stays; 404 `maintenance.photo_not_found` | `workorders.photos.delete` (sensitive: GM, MTS) | GDPR erasure | v0.2 | ☑ (3.10 review) |
| PurgeExpiredWorkOrderPhotos | Job | property job `maintenance.photo-retention` (daily): photos of work orders completed more than 12 months ago, 200 per run | system | retention | v0.2 | ☑ (3.10 review) |

**Assignee check (owner, 2026-12-15):** `AssignWorkOrder` asks Identity whether the assignee holds `workorders.execute` in
this tenant and property; otherwise 422 `maintenance.assignee_not_eligible`, nothing written, no event. A successful
assignment publishes `maintenance.work-order-assigned` (Notifications → the technician).

Periods in the list carry `workOrderCompleted` (the linked work order is done but the room is still blocked — return it?),
`prolonged` (open-ended out of service for at least the property's `oosWarningDays`, default 7) and `days`. The affected
reservations of the out-of-order screen come from Reservations (`GET /api/reservations/room-conflicts`, `rooms.set-ooo`).

Flow F-3 says "technician marks 305 OOO"; the permission matrix gives `rooms.set-ooo` to GM and MTS only, so the
technician reports a work order and the supervisor sets the period (matrix wins).

## 4. Contracts exposed (`Maintenance.Contracts`)
- `IMaintenanceApi.GetOperationalStateAsync(property, room, businessDate)` → `InService`/`OutOfOrder`/`OutOfService` —
  FrontDesk's room readiness (M4, sync dependency FrontDesk → Maintenance, modules.md §3). Runs in the caller's unit of work.
- `IMaintenanceAutomation.CreateWorkOrderAsync(room, category, priority, description)` → work order id — the staff command
  `CreateWorkOrder` for an automation rule (task 5.2, ADR-0035; orchestrator command, its own unit of work).
- Integration events (below).

Sync dependencies: `PropertySetup.Contracts` (rooms, settings). Consumes FrontDesk's `business-date-advanced` (asynchronous).

## 5. Events
- Published (outbox `maintenance.outbox_messages`): `maintenance.work-order-created`, `work-order-assigned` (task 2.4), `work-order-completed` (`openPeriodId`, additive, 2.7), `room-out-of-service-prolonged` (2.7: once per period, when the business date advances past the property's `oosWarningDays`; flag `prolonged_warned_at`), `room-operational-status-changed` (with `periodId`, `workOrderId`; a start carries the period's state and dates, a return `InService` from the return date with `to` = the former end).
- Consumed: `frontdesk.business-day-started`, `frontdesk.business-date-advanced` → local business date.
- Effects in Reservations (consumer of `room-operational-status-changed`, see reservations.md): local `room_blocks`; OOO → `out_of_order` +1 per night (M1, reality wins); conflicts (M2) as `reservations.inventory-conflict-detected` with reason `RoomOutOfOrder` (critical) or `RoomOutOfService` (warning), `roomId` and the affected reservations; no new assignment in a blocked period (M3, 422 `reservations.room_out_of_service`; suggestions and extensions skip the room); return → the remaining OOO nights are given back (M5).

## 6. Realtime
`maintenance.work-orders-changed` `{workOrderId | periodId}` to the maintenance department group (holders of
`workorders.execute` or `workorders.assign`) after every work order and period change — a hint; the screens reload.

## 7. Data
`maintenance.work_orders`, `operational_periods` (checks: state, range, OOO end; `EXCLUDE` constraint, `btree_gist` in schema `maintenance`), `business_dates`, outbox, inbox; RLS forced on all.

## 8. Tests
- Task 3.10 (`PhotoTests`, Testcontainers; `StorageTests` in BuildingBlocks without a database): the stored file (read from the volume) is a JPEG of 1600 px under the tenant prefix with **no EXIF GPS and no APP1 segment**, the signed URL serves exactly those bytes; **T5** another tenant gets 404 for the photo list and the upload, a URL with another tenant's key, a later expiry, another signature or none is 403 (also when signed in), a URL expires after 10 minutes (fake clock); **not images**: text as JPEG, PNG magic with garbage, SVG with a script, above 10 MB, SVG declared as PNG → 422 and nothing stored; declared as SVG, HTML or octet-stream → 415; more pixels than allowed → refused before decoding (unit test); reporter, supervisor and the six-photo limit, a housekeeper who did not report it is refused. Isolation suite: B's work order in the photo routes. Review (owner, 2026-12-26): a technician and the reporter get 403 for a deletion, a blank reason 400, a photo of another work order 404; the manager's deletion removes the file (checked on the volume) and the row, the earlier signed URL answers 403, the audit log holds the reason and kind and no key, `hos_app` cannot update or delete deletion records, a second deletion is 404; **retention** on a fake clock: kept at 11 months, gone (row and file) after 12 for the completed work order, the open one's photo stays, a second run changes nothing.
`HospitalityOS.Modules.Maintenance.Tests` (HTTP, Testcontainers):
- **M1/M5**: OOO for 3 nights → `out_of_order` 0,1,1,1,0; after night audit an early return gives back the 2 remaining nights, the past one stays; events `OutOfOrder`, `InService`.
- **M1/M2**: OOO over sold-out nights with an assigned reservation → one conflict `RoomOutOfOrder` with the room, the reservation and both nights; the segment shows `blockedBy: OutOfOrder` and stays on the room; after reassignment the flag is gone.
- **M2/M3**: open-ended OOS → conflict `RoomOutOfService`, inventory unchanged, a new assignment 422, suggestions skip the room.
- **M4** through the real port: OOS today → check-in refused even with a reason; after the return → 201.
- Periods: overlap 409 (also with an open end), past 422, OOO without end 400, adjacent periods allowed, raw overlapping insert → 23P01.
- Work orders: HK reports, MTS assigns, other technician 403, assignee starts and completes, the linked period stays open; REC reports but cannot set OOO.
- Isolation suite: B's work order and period in the routes, B's work order id in the body.
- **M7**: a work order of a room that is deactivated stays `Open`, in the list and the detail, with `roomInactive: true` and its room number.
- Tasks 2.4/2.7 (`MaintenanceUiSupportTests`): assignee check (housekeeper, other tenant, other property, unknown id → 422, no event; technician → 200 + `work-order-assigned`), assignee list, detail only for the assignee or a supervisor; completing the linked work order → `openPeriodId` + `workOrderCompleted`; an open-ended OOS of 8 days → one `room-out-of-service-prolonged` at the night audit (2-day one not), flag set; the out-of-order screen's affected reservations (no guest name, 403 for housekeeping, empty after reassignment).

## 9. Open issues / decisions
- ~~Assignees are not checked against Identity~~ — checked since task 2.4 (owner, 2026-12-15).
- ~~Task 2.7 reminders~~ — done: `openPeriodId` on completion and `room-out-of-service-prolonged` (Notifications to `rooms.set-ooo` holders).
- Housekeeping does not consume `room-operational-status-changed` yet (no effect defined in v0.1).

## Task 4.10 — translation on work orders (2026-12-27)
A work order opened from a guest request shows the guest's words in the hotel's language (`translation` on the work
order: `Translated` with text and language, `NotAllowed` — the guest did not allow AI processing, A8 —, `Unavailable`),
the original one tap away. Maintenance keeps its own copy (`request_translations`, key tenant + request, forced RLS) from
`guestservices.request-translated`; no synchronous dependency on GuestServices or the Concierge.

**Task 5.5 (v0.4):** the module's created work (request / task / work order) records its automation origin — `automation_execution_id`, `automation_rule_name`, `automation_rule_version` (migration `AutomationOrigin`), set from the scoped `AutomationActor` at creation — and returns it as `automation` (ADR-0035, automation-engine.md §6).
