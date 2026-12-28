# GuestServices Module

Status: In progress (task 3.3) · Schema: `guestservices` · Owner docs: `modules.md` row #10 · First release: v0.2

## 1. Purpose
Source of truth for guest **service requests** (intake from the guest app and from staff, routing, guest-visible status),
the **SLA** of each request and its **escalations**, and the **privacy dimension** of a room (Do Not Disturb / Make Up
Room, ADR-0005). Not: carrying the work out — "bring towels" becomes a Housekeeping task, "the AC is broken" a
Maintenance work order, and their completion closes the request (modules.md §1). Recovery signals and cases (S4, S5) are
v0.3; translation of the guest's text is task 3.6.

## 2. Aggregates and key entities
| Entity | Notes |
|---|---|
| `ServiceRequest` | Stay, room (from the stay), or an arriving reservation and its lines (early check-in); category, description (≤ 500), language, channel `GuestApp`/`Staff`, status `Open → Routed → InProgress → Completed` (`Cancelled` while active; a completed request can be reopened, S2), department, routed entity (task/work order), priority `Normal`/`High`/`Urgent`, SLA snapshot (`TargetMinutes`, `Level2AfterMinutes`), `DueAt`, `BreachedAt`, `EscalationLevel`, `ReopenCount`, `ClockStartedAt`. `xmin` row version. |
| `RequestEscalation` | One row per fired level; key `(tenant_id, request_id, level)` — **S3** is enforced by the database. |
| `SlaPolicy` / `CategoryRoute` | A property's own SLA and route per category (audited); without a row the catalogue default applies (**S1**, **S6**). |
| `StayRequestGate` | One row per stay that asked from the guest app; the per-stay limit locks it (`FOR UPDATE`) while counting and inserting. |
| `RoomPrivacy` | `None`/`DoNotDisturb`/`MakeUpRoom`, the stay that set it, since when, the local date DND started and whether the welfare signal fired (H4). |

**Categories** (catalogue in code, `RequestCatalog`): `Towels`, `Amenities`, `Cleaning` → Housekeeping; `MaintenanceIssue`
→ Maintenance; `Other` → no default route, so the front desk (**S6**); `EarlyCheckIn` (staff only) → Housekeeping, always.
Default SLA: towels/amenities 20 min, cleaning 45, maintenance 30, other 30, early check-in due at the wanted time;
level 2 after a further 30 minutes. `MaintenanceIssue` and `Other` need a description.

**SLA clock (S1, owner 2026-12-25):** real elapsed minutes. `DueAt = created + TargetMinutes` as a UTC instant; the
business date, the property's time zone and daylight saving never move it; screens show it in the property's local time.
An early check-in is due at the wanted local time on the arrival date (a time skipped by a DST change counts one hour
later on the wall clock, never earlier). Future option (open-questions Q24): per-department working hours that pause the clock.

**Escalation (S3):** the SLA sweep (property job every 30 s) marks an active request past `DueAt` breached
(`sla-breached`) and escalates it to level 1 — the department's supervisors (`hk.tasks.assign`, `workorders.assign`, or
`stays.check-in` for the front desk); at `DueAt + Level2AfterMinutes` to level 2 — front office management
(`recovery.cases.manage`). Each level once per request, also across reopens; a reopened request may breach again.

**Per-stay limit (owner 2026-12-25):** a stay's guest app may create 5 requests in 15 minutes and have 10 open; the
handler locks the stay's gate row, counts and inserts in the same transaction, so concurrent requests cannot both pass.
Answer: 429 `guest-services.too_many_requests` with `Retry-After`; the guest app shows its own localised text. Staff
requests are not limited.

**Smarter priority — early check-in (task 3.3, owner 2026-12-25):** staff record an early check-in for an arriving
reservation (confirmed, arrival today or later). It is `High` and routed to Housekeeping, which adds +40 to the task of
whatever room the reservation line holds now — computed when the list is read, so it appears once a room is assigned and
moves with a reassignment — and shows the wanted time as the task's due time. Done when the room becomes ready for the
arrival (`readyForArrival`) or the guest checks in; cancelled with the reservation.

**Privacy and Housekeeping (H4, owner 2026-12-25):** DND defers the room's stayovers that have not started; a started
task continues and the housekeeper sees DND live; "Leave and come back later" (assignee only, only on DND) defers it,
makes the room dirty and is audited. DND ending resumes deferred tasks with the same housekeeper. A stayover still
deferred when the business date ends expires (H6); the new day's stayover of a DND room starts deferred. MUR adds +15 to
the room's tasks, or creates a request task when none is open. Two consecutive local days of DND signal a welfare check
to the housekeeping supervisors once per DND period. Check-out (and a room move, for the old room) clears the privacy state.

## 3. Features (vertical slices)
| Feature | Type | Endpoint | Permission | Rules | Release | Status |
|---|---|---|---|---|---|---|
| `CreateMyRequest` | Command (guest, `Idempotency-Key`) | `POST /api/guest/requests` | `guest.requests.create` | S1, S6, limit | v0.2 | Done (3.3) |
| `ListMyRequests` | Query (guest) | `GET /api/guest/requests` | `guest.requests.view` | — | v0.2 | Done (3.3) |
| `GetMyPrivacy` / `SetMyPrivacy` | Query/command (guest) | `GET`/`PUT /api/guest/privacy` `{ state }` | `guest.privacy.set` | H4 | v0.2 | Done (3.3) |
| `CreateServiceRequest` | Command (`Idempotency-Key`) | `POST /api/guest-services/requests` | `requests.create` | S1, S6 | v0.2 | Done (3.3) |
| `ListServiceRequests` | Query | `GET /api/guest-services/requests` (active, then the last 24 h) | `requests.manage` | — | v0.2 | Done (3.3) |
| `ChangeServiceRequest` | Command | `POST /api/guest-services/requests/{id}/start` · `/completion` · `/cancellation` · `/reopening` | `requests.manage` | S2 | v0.2 | Done (3.3) |
| `ListRoomPrivacy` / `SetRoomPrivacy` | Query/command | `GET /api/guest-services/room-privacy`, `PUT …/room-privacy/{roomId}` | `requests.manage` | H4 | v0.2 | Done (3.3) |
| `ListCategoryPolicies` | Query | `GET /api/guest-services/category-policies` | `sla.view` | S1, S6 | v0.2 | Done (3.3) |
| `SetCategoryPolicy` | Command | `PUT /api/guest-services/category-policies` `{ category, department, targetMinutes, level2AfterMinutes }` | `sla.policies.manage` | S1, S6 | v0.2 | Done (3.3) |
| `EscalateOverdueRequests` | Property job (30 s) | — | — | S1, S3 | v0.2 | Done (3.3) |
| `SignalWelfareChecks` | Property job (5 min) | — | — | H4 | v0.2 | Done (3.3) |
| `ScanRecoverySignals` | Property job (1 min) | — | — | S4, S5 | v0.3 | Done (4.7) |
| `ListRecoveryCases` / `GetRecoveryCase` | Query | `GET /api/recovery/cases?status=Open\|Resolved`, `GET …/cases/{id}` | `recovery.cases.manage` | S5 | v0.3 | Done (4.7) |
| `RecordRecoveryAction` | Command | `POST /api/recovery/cases/{id}/actions` `{ kind: Note\|Gesture, text }` | `recovery.cases.manage` | — | v0.3 | Done (4.7) |
| `GrantRecoveryCredit` | Command | `POST /api/recovery/cases/{id}/credits` `{ amount, text }` | `recovery.compensate` | S5, B6 | v0.3 | Done (4.7) |
| `DecideRecoveryCredit` | Command | `POST /api/recovery/credits/{id}/approval` · `/rejection` | `recovery.compensation.approve` | S5 | v0.3 | Done (4.7) |
| `ResolveRecoveryCase` | Command | `POST /api/recovery/cases/{id}/resolution` `{ resolution, version }` | `recovery.cases.manage` | S5 | v0.3 | Done (4.7) |
| `GetRecoverySettings` / `SetRecoverySettings` | Query/command | `GET`/`PUT /api/recovery/settings` | `recovery.cases.manage` / `sla.policies.manage` | S4 | v0.3 | Done (4.7) |
| `SetServiceRequestPriority` | Command | `PUT /api/guest-services/requests/{id}/priority` `{ priority }` — an open request's priority (`Normal`/`High`/`Urgent`); a task or work order already created keeps its own; idempotent (E5) | `requests.manage` | — | v0.4 | Done (5.2) |

## 4. Contracts exposed (`GuestServices.Contracts`)
- Integration events (below), `RequestDepartments`, `RequestCategoryCodes`, `RoomPrivacyStates`, realtime message types.
- `IGuestServicesConcierge` for the Concierge (task 4.1, ADR-0033): `CreateRequestAsync(stay, category, description, language)` — channel `Concierge`, counted with the guest app under S7 (`GuestRequestGate`), new categories `Reception` (the concierge's handover) and `LateCheckOut` (reception decides), both to the front office (15 and 60 minutes); `SetPrivacyAsync(stay, state)`. Orchestrator commands after the guest's confirmation, each its own unit of work under the concierge's idempotency key. Concierge requests are translated like the guest app's.
- `IGuestServicesAutomation` for automation rules (task 5.2, ADR-0035): `CreateRequestAsync(room, category, description)` — the staff command `CreateServiceRequest` on the new channel **`Automation`** (never a repeat or unhappy-words recovery signal, S4; its SLA breaches and escalations still count); `SetPriorityAsync(request, priority)`; the query `CountStayRequestsAsync(stay, category, since)` (enrichment `stay.requestsInCategory24h`, the automation's own requests not counted).
- Uses: `IFrontDeskApi` (in-house stay by id or room, business date — new in 3.3), `IPropertySetupApi`,
  `IReservationsApi.GetArrivalAsync` (status, arrival date, each line's room; no booker data — owner 2026-12-25, ADR-0026).

## 5. Events
- Published: `service-request-created`, `service-request-routed`, `service-request-completed`, `service-request-cancelled`,
  `service-request-reopened`, `sla-breached`, `request-escalated`, `room-privacy-changed`, `welfare-check-due`,
  `request-translated`, `recovery-case-opened`, `recovery-case-resolved`, `recovery-compensation-granted`,
  `recovery-compensation-requested` (domain-events.md).
- Consumed: `housekeeping.cleaning-task-created` / `maintenance.work-order-created` (link the routed entity),
  `housekeeping.cleaning-task-completed` / `maintenance.work-order-completed` (complete, S2),
  `housekeeping.room-cleanliness-changed` with `readyForArrival` and `frontdesk.stay-checked-in` (complete an early
  check-in), `reservations.reservation-cancelled` (cancel it), `frontdesk.stay-checked-out` (clear privacy, cancel the
  stay's open requests), `frontdesk.stay-room-moved` (clear the old room's privacy).
- Reactions elsewhere: Housekeeping (request tasks, early check-in bonus, DND deferral, MUR), Maintenance (work orders),
  Notifications (escalations, welfare checks), Insights (board privacy).

## 6. Realtime
`guest-services.requests-changed` `{ requestId }` and `guest-services.privacy-changed` `{ roomId }` to the guest services
group (`…:d:guestservices`, holders of `requests.manage`) and to the stay group of the guest (`…:s:{stayId}`, guest hub
`/hubs/guest`, joined from the guest JWT's stay claim only). Hints only: screens reload through the API.

## 7. Data
Tables `service_requests`, `request_escalations` (PK = S3), `sla_policies` (check: 5–1440 minutes), `category_routes`,
`stay_request_gates`, `room_privacy`, `request_translations`; recovery (4.7, ADR-0034): `recovery_settings` (jsonb
weights), `recovery_signals` (unique `(tenant_id, key)`), `recovery_cases` (partial unique `(tenant_id, stay_id) WHERE
status = 'Open'`, S5), `recovery_actions` (amount `numeric(19,4)` + currency); outbox and inbox. Forced RLS on every table. `hos_platform` may read only
`(tenant_id, property_id)` of `service_requests` and `room_privacy` (to list properties for the two jobs).

## 8. Tests
`HospitalityOS.Modules.GuestServices.Tests`: routing and property routes (S6), completion through the task and reopen
(S2), the queue actions, staff requests, a guest's boundaries (other room, stay and tenant; staff endpoints), the old token
after check-out, the per-stay limit (sequential and 12 in parallel — break attempt), S1 across DST changes, midnight and
time zones and across a night audit, S3 under concurrent sweeps and across a reopen, H4 deferral/resume, DND while
cleaning and "leave for later" (audited), H4 + H6 expiry, MUR, the early check-in bonus following assignments, realtime
groups (staff and guest hubs). The endpoint isolation suite covers every new endpoint (B's request id in `IsolationSeed`).

## 9. Open issues / decisions
- ADR-0026 (routing, SLA clock, per-stay limit, early check-in query edge, guest hub).
- Q24: per-department working hours that pause the SLA clock (future option, owner 2026-12-25).
- v0.3: recovery signals and cases (S4, S5) — done in 4.7, ADR-0034; tests in `RecoveryTests` (signals once, one case
  under six concurrent scans, the property's weights and window, credits within/above the limit, resolve once). Task 3.6: translation of the guest's text (with the AiProcessing consent).

**Task 5.5 (v0.4):** the module's created work (request / task / work order) records its automation origin — `automation_execution_id`, `automation_rule_name`, `automation_rule_version` (migration `AutomationOrigin`), set from the scoped `AutomationActor` at creation — and returns it as `automation` (ADR-0035, automation-engine.md §6).
