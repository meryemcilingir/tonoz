# Notifications Module

Status: In progress (task 2.7 v0.1 basic; task 3.9 notification center and shift handover) · Schema: `notifications` · Owner docs: `modules.md` row #14

## 1. Purpose
In-app notifications for staff: the bell and its panel (task 2.7). Built only from other modules' integration events;
Notifications owns no business state and decides nothing — it tells the right people. Email delivery, shift handover and
preferences come with v0.2.

## 2. Aggregates and key entities
| Entity | Invariants |
|---|---|
| **Notification** | One staff member (`recipient_id`) in one property; `kind` + `parameters` (text parameters such as room number, dates, counts — **no personal data**: the client builds the sentence in the user's language from `notifications.kind.<kind>`), `severity` (`critical`/`warning`/`info`, colour = meaning), `link` (staff app route), `source_event_id`, `created_at`, `read_at`. One per source event and recipient (unique index; the inbox already makes consumers idempotent). Only the recipient reads or marks it. |

**Recipients by permission (owner, 2026-12-15):** whoever the permission matrix allows to act — resolved through
`IIdentityApi.ListWithPermissionAsync` in the event's tenant and property (sync dependency Notifications → Identity), or a
single user named by the event (an assignee).

| Event | Kind | Recipients | Severity | Link |
|---|---|---|---|---|
| `housekeeping.cleaning-task-assigned` (not a self-claim) | `task-assigned` | the assignee | info | `/housekeeping/my-tasks` |
| `maintenance.work-order-assigned` | `work-order-assigned` | the assignee | info | `/maintenance/work-orders/{id}` |
| `reservations.inventory-conflict-detected` (with reservations) | `conflict` | `reservations.assign-room` (GM, FDM, REC) | critical (OOO) / warning | first affected reservation |
| `housekeeping.room-cleanliness-changed` with `readyForArrival` | `room-ready` | `stays.check-in` | info | `/front-desk` |
| `maintenance.work-order-completed` with `openPeriodId` (roadmap note 2.7 a) | `return-to-service` | `rooms.set-ooo` (GM, MTS) | warning | `/maintenance/rooms` |
| `maintenance.room-out-of-service-prolonged` (note 2.7 b) | `oos-prolonged` | `rooms.set-ooo` | warning | `/maintenance/rooms` |
| a handover prepared (task 3.9, no event) | `handover-posted` | `handover.approve`, not the author | info | `/handovers/{id}` |
| a handover approved (task 3.9) | `handover-approved` | the author | info | `/handovers/{id}` |

**Task 3.9 (ADR-0031):** **OpenItem** — a read model of unfinished work kept from events (requests, orders, late charges,
work orders; opened/closed/reopened, no personal data); **Handover** — shift, note, who/when prepared and approved,
audited, `xmin` row version; **HandoverItem** — the snapshot of the open items when it was prepared (rules N1, N2).

## 3. Features (vertical slices)
| Feature | Type | Endpoint | Permission | Rules | Release | Status |
|---|---|---|---|---|---|---|
| ListMyNotifications | Query | `GET /api/notifications` → `{unread, items[30]}` newest first, own only, selected property | `notifications.view` | — | v0.1 | ☑ |
| MarkNotificationRead | Command | `POST /api/notifications/{id}/read` (someone else's → 404, not revealed) | `notifications.view` | — | v0.1 | ☑ |
| MarkAllNotificationsRead | Command | `POST /api/notifications/read` | `notifications.view` | — | v0.1 | ☑ |
| ListMyNotifications (center) | Query | `GET /api/notifications?before=&unreadOnly=` → 30 per page, `hasMore` | `notifications.view` | — | v0.2 | ☑ (3.9) |
| ListHandoverOpenItems | Query | `GET /api/handovers/open-items` | `handover.write` | N2 | v0.2 | ☑ (3.9) |
| PrepareHandover | Command | `POST /api/handovers` `{shift, note?}` → 201 with the snapshot; approvers notified | `handover.write` | N2 | v0.2 | ☑ (3.9) |
| ListHandovers / GetHandover | Query | `GET /api/handovers` (30 latest, counts per kind, names) · `GET /api/handovers/{id}` (snapshot, items done since, `mayApprove`) | `handover.view` | — | v0.2 | ☑ (3.9) |
| ApproveHandover | Command | `POST /api/handovers/{id}/approval` → 200; 409 `handover_already_approved`, 422 `handover_own` | `handover.approve` | N1 | v0.2 | ☑ (3.9) |
| Consume open items | Consumers | request created/completed/cancelled/reopened, order placed/delivered/cancelled/rejected, late charge recorded/resolved, work order created/completed | system | — | v0.2 | ☑ (3.9) |
| RebuildOpenItems | Manual job | process mode `rebuild-open-items` (deployment.md §3): every property's open items from the owning modules' state through `IGuestServicesOpenWork`, `IDiningOpenWork`, `IBillingOpenWork`, `IMaintenanceOpenWork` — adds missing, reopens, closes finished; idempotent | system | — | v0.2 | ☑ (owner, 2026-12-26) |
| PruneNotifications | Job | property job `notifications.retention`, daily: notifications and finished open items older than 90 days | system | — | v0.2 | ☑ (3.9) |

`notifications.view` is a new permission held by every staff role of a tenant (security-and-authorization.md §4).

## 4. Contracts exposed (`Notifications.Contracts`)
- `NotificationsMessageTypes.Created` (realtime message type).
- `INotificationsAutomation.NotifyAsync(source, audiencePermission, ruleName, message, room?, link)` (task 5.2, ADR-0035): an `info` notification of the new kind **`automation`** (parameters `rule`, `message`, `room`; link to the execution) to every holder of the permission in the property, once per source and recipient. Orchestrator command of an automation rule's `notify` action. Consumes `automation.loop-prevented` → kind **`automation-loop-prevented`** (warning, reason `Cycle`/`Depth`) to `automations.manage` holders.

Sync dependencies: `Identity.Contracts` (recipients), `PropertySetup.Contracts` (room numbers). Consumes events of
Reservations, Housekeeping and Maintenance (asynchronous).

## 5. Events
- Published: none in v0.1 (`notifications.handover-posted` is v0.2).
- Consumed (inbox `notifications.inbox_messages`): see the table in §2.

## 6. Realtime
`notifications.created` `{id, kind}` to the recipient's user group (`t:…:p:…:u:{userId}`), after the commit. The bell
reloads through the API and announces the arrival politely (`aria-live`).

## 7. Data
`notifications.notifications` (index `(tenant_id, property_id, recipient_id, created_at)`; unique
`(tenant_id, source_event_id, recipient_id)`; `parameters` jsonb), inbox; RLS forced. Retention follows with the
platform maintenance jobs (v0.2).

## 8. Tests
`HospitalityOS.Modules.Notifications.Tests` (HTTP, Testcontainers): an out-of-order conflict notifies REC, FDM and GM
(critical, room number, link to the reservation) but not HK or MTS; an assignment notifies the assignee, a self-claim
does not; only the recipient can mark a notification read (404 for a colleague, who sees none); an inspected room with
an arrival today tells the front desk (and a merely clean room does not, inspection being required); completing the work
order of a blocked room asks the supervisors; "mark all" clears the bell. Isolation suite: B's notification in the routes.
Task 3.9 (`HandoverTests`): the open items list holds exactly one open request, order, late charge and work order and
leaves out the completed work order, the delivered order and the settled late charge (requests and work orders through
the real endpoints, Dining's and Billing's events as those modules publish them); the handover snapshot stays as prepared
and marks a work order finished later; FDM is told, the author is not. **N1 break attempts:** a receptionist and a
housekeeper (no `handover.approve`) 403, the author 422, a second approval 409 (the first approver stays), two approvals
at the same moment → exactly one 200 and one 409; the approval is in the audit log; the author is told. Notification center:
30 per page with `hasMore`, the next page strictly older, unread only; retention deletes what is older than 90 days.
Isolation suite: B's handover in the routes.

## 9. Open issues / decisions
- Email delivery and per-user preferences: later (ADR-0031 follow-ups). Handover and retention: done in 3.9.
