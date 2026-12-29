# Housekeeping Module

Status: In progress (tasks 2.1, 2.2 done) · Schema: `housekeeping` · Owner docs: `modules.md` row #8 · First release: v0.1

## 1. Purpose
Source of truth for the **cleanliness dimension** of every room (ADR-0005), cleaning tasks, assignments and inspections.
It does not own guest requests (GuestServices, v0.2) or occupancy (FrontDesk): it learns about stays from FrontDesk's
events and answers FrontDesk's synchronous readiness query (F1).

## 2. Aggregates and key entities
| Entity | Invariants |
|---|---|
| **RoomCleanliness** (one row per room, key `tenant_id, room_id`) | **H2**: `Dirty → Cleaning → Clean → Inspected`; any state → `Dirty`. A forbidden step answers 422 `housekeeping.invalid_cleanliness_transition`. `xmin`: two concurrent changes of one room — the second answers 409. A room without a row is *unknown* (no readiness warning). A new room (`property.room-changed`) starts `Clean`; the dev seed sets every template room `Clean` (owner, 2026-12-13). |
| **CleaningTask** | Types `Departure`/`Stayover`/`TouchUp`/`Request`; status `Open → Assigned → InProgress → Completed` (`Cancelled` for tasks that never started; `Expired` for a stayover of an earlier business date that never started, **H6**; `Deferred` is DND, v0.2). **H1**: one departure task per stay and room it leaves — unique partial index `ux_cleaning_tasks_departure (tenant_id, stay_id, room_id) WHERE type = 'Departure'` (a room move cleans the old room, check-out the last one). One stayover per stay and business date: `ux_cleaning_tasks_stayover`. **H3**: only the assignee starts and completes (403 `housekeeping.not_your_task`); a claim takes an unassigned open task, two concurrent claims serialise on `xmin` — the first wins, the second answers 409 `housekeeping.task_already_claimed`; a supervisor assigns and reassigns tasks that have not started (422 `housekeeping.task_not_assignable` afterwards). **Delivery** request tasks (towels, amenities; `is_delivery`) start and complete without changing the room's cleanliness; other request tasks in a clean room make it Dirty first (H2 note, owner 2026-12-25). |
| **Inspection** | One per task (unique index); only for a completed task whose room is still `Clean`. Passed → room `Inspected`; failed → room `Dirty` and a `TouchUp` task assigned to the same housekeeper with the inspector's notes (owner, 2026-12-13). |
| **InHouseStay** (local copy) | Kept from `stay-checked-in` / `-room-moved` / `-extended` / `-checked-out` (Housekeeping may not call FrontDesk): room, expected departure, VIP flag. Input of stayovers and of the VIP bonus. |
| **ExpectedArrival** (local copy) | Kept from `reservations.room-assigned` / `room-unassigned` (room, dates, ETA); check-in leaves a tombstone (`checked_in`) instead of deleting: FrontDesk's and Reservations' outboxes are processed independently, so a line's `room-assigned` can arrive after its `stay-checked-in` and must not bring the arrival back (found by `H5_…` test). Pruned when the business date passes the segment. |
| **HousekeepingBusinessDate** (local copy) | From `frontdesk.business-day-started` and `frontdesk.business-date-advanced`, else the property's local date: which arrivals are "today". |

**Priority (v0.1, release-scope.md "simple priority")**: departure 50, touch-up 40, request 30, stayover 20, +20 for a VIP
stay; **+30 when the room expects a guest today** (task 2.2: an arrival segment from `reservations.room-assigned` starting on
the business date). The arrival bonus is added when the list is read (assignments change after the task was created), so
`priorityScore` in a response is the effective one. Lists sort by score, then the **earliest ETA** (unknown last, owner
2026-12-14), then age. Deterministic from stored inputs. **H5 in full (task 5.8, v0.4):** `PriorityScore` adds room type demand and task age and returns the reasons (`priorityReasons`); see business-rules.md H5.

**Due by**: the property's check-in time on the task's business date (local time → UTC).

## 3. Features (vertical slices)
| Feature | Type | Endpoint | Permission | Rules | Release | Status |
|---|---|---|---|---|---|---|
| ListRoomCleanliness | Query | `GET /api/housekeeping/rooms` | `hk.board.view` | H2 | v0.1 | ☑ |
| ListCleaningTasks | Query | `GET /api/housekeeping/tasks` (active + completed awaiting inspection) | `hk.tasks.assign` | H3 | v0.1 | ☑ |
| ListMyCleaningTasks | Query | `GET /api/housekeeping/tasks/mine` (mine + claimable) | `hk.tasks.execute` | H3 | v0.1 | ☑ |
| ClaimCleaningTask | Command | `POST /api/housekeeping/tasks/{id}/claim` | `hk.tasks.execute` | H3 | v0.1 | ☑ |
| AssignCleaningTask | Command | `PUT /api/housekeeping/tasks/{id}/assignee` `{assigneeId}` | `hk.tasks.assign` | H3 | v0.1 | ☑ |
| StartCleaningTask | Command | `POST /api/housekeeping/tasks/{id}/start` | `hk.tasks.execute` | H2, H3 | v0.1 | ☑ |
| CompleteCleaningTask | Command | `POST /api/housekeeping/tasks/{id}/completion` | `hk.tasks.execute` | H2, H3 | v0.1 | ☑ |
| InspectCleaningTask | Command | `POST /api/housekeeping/tasks/{id}/inspection` `{result, notes?}` | `hk.tasks.inspect` | H2 | v0.1 | ☑ |
| CreateCleaningTask | Command | `POST /api/housekeeping/tasks` `{roomId, notes}` → 201: a `TouchUp` task with a note for an active room (today's business date, the in-house stay if any); idempotent (E5). The supervisor's command — also what an automation rule runs (ADR-0035) | `hk.tasks.assign` | H1 | v0.4 | ☑ (5.2) |
| ListCleaningAssignees | Query | `GET /api/housekeeping/tasks/assignees` → `[{id, displayName}]` (Identity: holders of `hk.tasks.execute` in the property) | `hk.tasks.assign` | H3 | v0.1 | ☑ |

**Assignee check (owner, 2026-12-15):** `AssignCleaningTask` asks Identity (`IIdentityApi.HasPermissionAsync`, sync
dependency Housekeeping → Identity) whether the assignee holds `hk.tasks.execute` **in this tenant and property**; anyone
else — a receptionist, a housekeeper of another tenant or of another property of the same tenant, an unknown id — gets
422 `housekeeping.assignee_not_eligible` and nothing is written.

`awaitingInspection` in a task answers whether the property requires inspection (`PropertySettingsInfo.InspectionRequired`,
added additively to PropertySetup's contract) and the completed task's room is still `Clean` and not inspected. Inspection is
never a check-in condition: F1 accepts `Clean` and `Inspected`.

## 4. Contracts exposed (`Housekeeping.Contracts`)
- `IHousekeepingApi.GetCleanlinessAsync(property, room)` → `RoomCleanlinessState?` — FrontDesk's room readiness (F1, sync
  dependency FrontDesk → Housekeeping, modules.md §3). Runs in the caller's unit of work.
- `IHousekeepingAutomation.CreateTaskAsync(room, notes)` → task id — the `CreateCleaningTask` command for an automation rule (ADR-0035; orchestrator command, its own unit of work under the rule's idempotency key).
- Integration events (below).

Sync dependencies: `PropertySetup.Contracts` (rooms, settings). Consumes FrontDesk's and PropertySetup's events (asynchronous).

## 5. Events
- Published (outbox `housekeeping.outbox_messages`): `housekeeping.cleaning-task-created`, `cleaning-task-assigned` (with `roomId`), `cleaning-task-completed` (`durationMinutes` start → completion), `room-cleanliness-changed` (`readyForArrival`, additive, task 2.7: the room just became `Inspected` — or `Clean` without required inspection — and a guest is expected in it today).
  - `reservations.room-assigned` / `room-unassigned`, `frontdesk.stay-checked-in` → the arrival copy (task 2.2).
- Consumed (inbox `housekeeping.inbox_messages`):
  - `frontdesk.stay-checked-out` → **H1**: room `Dirty`, one departure task (skipped when one exists; the unique index refuses a concurrent duplicate), not-started stayovers of the stay cancelled, in-house copy removed.
  - `frontdesk.stay-room-moved` → old room `Dirty` + departure clean; the stay's not-started stayover follows it to the new room.
  - `frontdesk.business-date-advanced` → **stayovers, generated daily** (owner, 2026-12-13): one per in-house stay whose expected departure is after the new date; the room becomes `Dirty`. **H6** (owner, 2026-12-15): stayovers of earlier dates that never started (`Open`/`Assigned`) become `Expired`; one already `InProgress` is kept, its room gets no new stayover and stays `Cleaning`; departure tasks are never touched.
  - `frontdesk.stay-checked-in`, `frontdesk.stay-extended` → in-house copy.
  - `property.room-changed` → a room Housekeeping does not know yet starts `Clean`; a deactivated room (`isActive: false`, ADR-0021, M7) has its unfinished tasks (open, assigned, in progress, deferred) cancelled — never deleted — each with a `task_cancellations` row (`[Audited]`: reason `room deactivated`, previous status) and the room-level `tasks-changed` hint.

## 6. Realtime
`housekeeping.tasks-changed` `{taskId, roomId}` to the housekeeping department group (`t:…:p:…:d:housekeeping`, holders of
`hk.tasks.execute` or `hk.tasks.assign`) after every task creation, claim, assignment, start, completion and inspection —
a hint: "My tasks" and the supervisor page reload through the API. Sent after the commit (realtime.md §6).
Also `{roomId}` (no task id) when a room with an unfinished task gains or loses today's arrival (`room-assigned`,
`room-unassigned`, check-in): the task's arrival bonus and ETA changed, so the lists reorder.

## 7. Data
`housekeeping.room_cleanliness`, `cleaning_tasks` (unique partial indexes above), `inspections` (unique per task),
`in_house_stays`, `expected_arrivals`, `business_dates`, `task_cancellations` (ADR-0021; audited), outbox, inbox; RLS forced on all. Migration: `dotnet ef migrations add <Name> --project src/Modules/Housekeeping/HospitalityOS.Modules.Housekeeping --startup-project src/Modules/Housekeeping/HospitalityOS.Modules.Housekeeping --output-dir Infrastructure/Migrations`.

## 8. Tests
`HospitalityOS.Modules.Housekeeping.Tests` (HTTP, Testcontainers, stays checked in and out through FrontDesk):
- **H1**: check-out → room `Dirty`, exactly one departure task (VIP priority 70), one `cleaning-task-created`; a second departure task for the stay is refused by `ux_cleaning_tasks_departure`.
- **H2**: claim → start (`Cleaning`) → complete (`Clean`, awaiting inspection) → inspect (`Inspected`); complete before start, inspection before completion and a second inspection are refused; events `Dirty, Cleaning, Clean, Inspected`. Failed inspection → `Dirty` + touch-up assigned to the same housekeeper.
- **H3**: 10 parallel claims → exactly one 200, one `cleaning-task-assigned`; only the assignee starts; a supervisor reassigns until the task starts; a housekeeper can neither assign nor list all tasks (403).
- **F1** through the real port: check-in into the dirty room → 422 `frontdesk.room_not_ready`; after the clean → 201.
- Stayovers: night audit → one stayover for the stay that does not leave, room `Dirty`; a second one for the same date is refused by the index. `H6_new_business_date_expires_not_started_stayovers_keeps_the_one_in_progress_and_never_departures` (open and assigned → `Expired`, in progress kept with the room `Cleaning` and no new stayover, departure untouched); the demo seed test checks H6 over 30 days of history and at the next night audit. Room move → old room `Dirty` + departure clean. A room created through PropertySetup starts `Clean`.
- Isolation suite: B's cleaning task in the routes.
- **M7** (ADR-0021): deactivating two rooms cancels the open and the in-progress departure task, two audit entries with reason `room deactivated`, previous status kept, the room-level hint arrives and the tasks leave the list; a completed task of a deactivated room stays `Completed`. **H5 hint**: assigning today's arrival to a room with an open task sends `tasks-changed` `{roomId}` and the task shows the arrival (+30).
- Task 2.2 (`HousekeepingUiSupportTests`): **assignee check** — a receptionist, a housekeeper of another tenant, one of another property of the same tenant and an unknown id all get 422 `assignee_not_eligible`, nothing is written, a housekeeper of the property is accepted; the assignee list contains only the property's housekeepers; a housekeeper cannot list it (403). **H5 arrival priority** — departures in rooms with arrivals at 13:00 and 18:00 come before the one without, the earlier ETA first, score +30.

## 9. Open issues / decisions
- ~~The assignee of `PUT …/assignee` is not checked against Identity~~ — checked since task 2.2 (owner, 2026-12-15; see §3).
- "Swipe to start/complete" (apps-pages-and-flows.md) is v0.1 buttons only (owner, 2026-12-15): one large button per card meets WCAG 2.5.1 without a gesture; swipe can come with the polish pass.
- DND deferral (H4), request tasks and the full priority score (H5) follow in v0.2/v1.0 (release-scope.md).

**Task 5.5 (v0.4):** the module's created work (request / task / work order) records its automation origin — `automation_execution_id`, `automation_rule_name`, `automation_rule_version` (migration `AutomationOrigin`), set from the scoped `AutomationActor` at creation — and returns it as `automation` (ADR-0035, automation-engine.md §6).
