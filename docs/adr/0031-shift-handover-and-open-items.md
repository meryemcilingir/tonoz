# 0031. Shift handover from an event-fed list of open items, approved once by someone else

- Status: Accepted
- Date: 2026-12-26

## Context
Task 3.9: the full notification center and a shift handover "with open items and acknowledgement". The owner's brief
(2026-12-26): an **approved** shift handover listing open **requests, orders, late charges and work orders**; break
attempt — a handover approved twice, or by someone without the permission, is refused. The four kinds of work live in
four modules (GuestServices, Dining, Billing, Maintenance); Notifications, which owns the handover (domain-events.md,
entities.md), may synchronously use only Identity and PropertySetup. Choices marked ◆ are Claude's (unattended run).

## Decision
1. **Open items are a read model kept from events** ◆, not queries into four modules: Notifications already consumes
   events of all four, so no synchronous dependency is added and the module graph stays as documented. Opening events:
   `service-request-created`, `order-placed`, `late-charge-recorded`, `work-order-created`; closing: request completed or
   cancelled (reopened opens it again), order delivered, cancelled or rejected, late charge resolved, work order completed.
   Within a module's outbox the order is kept, so a close never overtakes its open. A row holds the room number, a
   category/priority/amount — no guest name or text. It is never the truth: the owning module decides; the list only says
   what to look at. Items opened before 3.9 was deployed are not in it ◆ (no backfill: open items age out within a shift
   or two; the seed plays its history through the real endpoints). *Amended 2026-12-26: a rebuild fills them in — see
   below.*
2. **A handover** (`notifications.handovers`, audited) is prepared by anyone with `handover.write`: shift (Morning,
   Evening, Night ◆), an optional note (2000 characters), and a **snapshot** of the open items at that moment
   (`handover_items`) — it reads the same later; the detail marks items finished since ("done at …") ◆. One handover per
   property, not per department ◆: the four kinds already map to the departments and the list groups them.
3. **Approval:** `POST /api/handovers/{id}/approval`, permission **`handover.approve`** (new, operational ◆: GM, FDM,
   HKS, MTS, FBM — the supervisors who take over a shift ◆). Once: a second approval is 409
   `notifications.handover_already_approved`; never by its author ◆ (422 `notifications.handover_own`); two approvals at
   the same moment serialise on the row version (`xmin`) and the loser gets the same 409. Approvers are notified when a
   handover is posted (`handover-posted`, not the author), the author when it is approved (`handover-approved`).
4. **Notification center:** `GET /api/notifications?before=&unreadOnly=` pages back 30 at a time (`hasMore`), the staff
   app's **Notifications** page (filter, older pages, mark all read); notifications older than 90 days are deleted daily
   ◆ (property job `notifications.retention`, also finished open items).
5. Names, not ids: handover responses carry the display names of who prepared and approved (Identity's staff list).

## Consequences
- Positive: the handover is one call away for every department, never blocked by another module being slow or down;
  the approval rule is enforced in the database (row version) and tested as a race.
- Negative: the list is eventually consistent (seconds behind the owning module); items opened before deployment are
  missing until they close.
- Follow-up: `notifications.handover-posted` event for Insights (catalog, v0.2) when a consumer needs it; per-department
  handovers and mentions if hotels ask; e-mail delivery of notifications.

## Alternatives considered
- **Query the four modules at handover time** — rejected for now: four new synchronous edges into Notifications, and the
  handover would fail when one module fails.
- **Put the handover in Insights** — rejected: the catalog and entities place it in Notifications, next to the people it tells.
- **Approval by anyone with `handover.view`** — rejected: the owner asked for a permission to be refused.

## Amendment (2026-12-26, owner): open-items rebuild
The read model only knows items whose events it has seen. The owner asked for a rebuild command following the pattern of
the Insights rebuild (modules.md §2, data-and-persistence.md §6): a **maintenance job, not run time**.
- **`RebuildOpenItems`**, a manual property job (`AddManualPropertyJob`: never scheduled, only run by name), started by the
  process mode **`rebuild-open-items`** after the migrator (deployment.md §3, step 2a). Properties are listed from
  `property.rooms` (the existing column grant to `hos_platform`), so a property Notifications has never heard of is
  included; each runs as `hos_app` in its tenant (T4).
- It calls four new query contracts — `IGuestServicesOpenWork`, `IDiningOpenWork`, `IBillingOpenWork`,
  `IMaintenanceOpenWork` — the only synchronous use of those modules by Notifications, like the Insights rebuild's. The
  rows carry exactly what the opening events carry (room, category/priority, amount), never personal data.
- It **converges** on the owning modules: a missing item is added (opened when the source was), an item closed here but
  open there is opened again, one open here but finished there is closed (a lost closing event) ◆. A second run with the
  same state changes no row (tested); handover snapshots are never touched.
- Run while the API serves, a race with a closing event can leave an item open until the next run ◆ — the deploy step runs
  it before the new API starts, and it can be repeated at any time.
