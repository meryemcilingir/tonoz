# Insights Module

Status: Board and timeline done (tasks 2.5, 2.6: backend and screens) · Schema: `insights` · Owner docs: `modules.md` row #15 · First release: v0.1 (board, timeline)

## 1. Purpose
Read models only (CQRS where it pays off): the **Live Room Board** (task 2.5), the Ops Timeline (2.6) and later KPIs and
reports. Insights owns no write-side state and has **no synchronous dependency** (modules.md §3): it references other
modules' Contracts for their integration events only, and it uses plain ids, never their id types (the architecture test
would count those as a synchronous edge). It publishes no events (no outbox).

## 2. Read models
### Live Room Board (task 2.5)
Four dimensions, each owned elsewhere (ADR-0005), composed per room:

| Table | Fed by | Holds |
|---|---|---|
| `board_rooms` | `property.room-changed`; `frontdesk.room-occupancy-changed`; `housekeeping.room-cleanliness-changed` | number, floor, type, active; occupancy + stay; cleanliness (null = not reported); the room's board `sequence` |
| `board_room_types` | `property.room-type-changed` | type code |
| `board_stays` | `frontdesk.stay-checked-in` / `-extended` / `-room-moved` / `-checked-out` | in-house stay: line, room, VIP, expected departure |
| `board_arrivals` | `reservations.room-assigned` / `room-unassigned` (new, task 2.5); removed at check-in | the room segment of each line before check-in, with the booker's ETA (`expected_arrival_time`, additive) |
| `board_periods` | `maintenance.room-operational-status-changed` | OOO/OOS periods `[from, to)`; an early return shortens them |
| `business_dates` | `frontdesk.business-date-advanced` (first value also from check-in/out events) | Insights' copy of the business date |
| `properties` | `property.settings-changed` (`timeZoneId`, additive) | the time zone: until a business date is known, "today" is the property's local date (as FrontDesk starts it); the seeds write it too |
| `board_sequences` | every change | the board's own monotonic sequence per property (realtime.md §4); its row lock is every board consumer's first database operation (lock ordering, messaging-and-consistency.md) |

An entry (`GET /api/insights/room-board`) is computed for the business date: `operational` = the period covering it, else
`InService`; `privacy` = `None` until GuestServices (v0.2); `arrivalToday` = a segment starting today (`expectedArrivalTime` = the earliest ETA of those segments, null without one); `departureToday` =
occupied and the stay's expected departure is today; flags `Vip` (in-house VIP stay) and `Conflict` (an arrival segment of
the room overlaps one of its OOO/OOS periods — M2; cleared by reassignment or return to service). No guest names: events
carry no personal data.

Rooms seeded by SQL never produced `property.room-changed`; the dev seed and the test hotel seed therefore write the board
rows the structure events would have built (owner, 2026-12-13). A dimension event for an unknown room opens a partial row
that `room-changed` completes. The manual rebuild job (phase 5, an orchestrator — modules.md §2, data-and-persistence.md §6)
will replace these seed rows.

### Ops Timeline (task 2.6; v0.2 events since 3.12; automation since 5.4a)
**Since task 5.4a (v0.4):** `automation.rule-executed` (summary: the rule's name, status, trigger type and action counts;
room of the triggering event) and `automation.loop-prevented` (rule's name, reason, depth) — the rule's name is a
manager's label: in the summary, never in the payload (like a stock item's name). Entries an automation caused keep the
envelope's actor `Automation`; the screen marks them "Automation". Server-side filters and older pages (§3).
**Since task 3.12:** the v0.2 TL events are on the timeline too — `guestservices.*` (request created, routed, completed —
"after its SLA" when late —, reopened, cancelled, SLA breached, escalated, room privacy, welfare check), `dining.*` (order
placed, status, delivered, cancelled — with unbilled food —, stock low), `billing.late-charge-recorded/resolved` and
`housekeeping.cleaning-task-deferred`, with module filters "Guest requests" and "Room service". Excluded from the payload:
the guest's request text (`Description`), kitchen and manager reasons and notes, the housekeeper's deferral reason.
`identity.staff-invited/joined` and `simulation.run-*` are not published yet (no outbox there), so they are not shown.

`timeline_entries`: one entry per integration event marked **TL** in domain-events.md that exists in v0.1 (reservations
created/modified/cancelled/no-show, room assigned, inventory conflict; stay checked in/out/extended/moved, night audit
completed, business date advanced; charge posted, payment recorded, entry reversed; cleaning task created/assigned/completed,
room cleanliness changed; work order created/completed, room operational status changed). Fed by one consumer
(`TimelineConsumer`) that picks the room and the summary arguments per event; `TimelineRecorder` stores:
- `sequence` — the timeline's **own** number per property, from `timeline_sequences` (`ON CONFLICT … RETURNING`); the row
  lock lasts until the commit, so numbers follow commit order and an incremental catch-up never skips a late commit;
- `summaryKey` = `timeline.<event type>` and `summaryArgs` (strings: room number, dates, amounts `0.00` + currency, reason…)
  — the EN/TR texts are client translations (Transloco) that come with the screens (owner, 2026-12-13);
- `actorType`/`actorId` and `correlationId` from the envelope (no actor name: Insights may not read Identity), `roomId` +
  `roomNumber` from the board, `occurredAt`, and the event's data as `payload` — **filtered by an allow-list**
  (`TimelinePayload`, owner 2026-12-14): every field of every TL event is either allowed or excluded (tested, so a new
  event field fails the build's tests until it is classified); guest identifiers (`guestId`, `guestIds`) and staff free
  text (room-move, reversal and OOO/OOS `reason`) are excluded from the payload and from `summaryArgs`, so the room-move
  entry shows no reason (it stays in FrontDesk). GDPR erasure (task 6.3) must still cover the timeline;
- unique `(tenant_id, event_id)` — an event appears once.
**Retention 90 days** (entities.md): the daily property job `insights.timeline-retention` (`PruneTimeline`) deletes older
entries; `hos_platform` lists the pairs with `SELECT (tenant_id, property_id)` only (and `USAGE` on the schema).

## 3. Features
| Feature | Type | Endpoint | Permission | Release | Status |
|---|---|---|---|---|---|
| GetRoomBoard | Query | `GET /api/insights/room-board` → `{businessDate, sequence, rooms[]}` | `hk.board.view` | v0.1 | ☑ |
| GetTimeline | Query | `GET /api/insights/timeline?afterSequence=&beforeSequence=&limit=&module=&actor=&room=&date=` → `{entries[], latestSequence, resetRequired, hasOlder}` (oldest first; default 50, max 200; without a cursor the latest page; `resetRequired` when the catch-up is longer than `limit` or older than the retained entries — the client replaces its list). Task 5.4a: `beforeSequence` pages back through the 90 days (`hasOlder`); the filters — module (also `automation`), actor type (`Staff`/`System`/`Automation`), room number, a day in the property's time zone — apply to every page; with both cursors `afterSequence` wins | `timeline.view` | v0.1 (filters v0.4) | ☑ |

## 4. Contracts exposed (`Insights.Contracts`)
`InsightsMessageTypes` — realtime message type names. `IInsightsTimelineHistory.ListAsync(eventType, since, limit)` (task 5.4): the current property's stored entries of one event type, newest first (≤ 5000), with the allow-listed payload — the automation dry-run's source (AU5; modules.md §3: Automation → Insights). No integration events.

## 5. Events
Consumed (inbox `insights.inbox_messages`), see §2. Every consumer is an upsert to the event's state; the inbox skips
redeliveries.

## 6. Realtime
After each change the consumer numbers the changed rooms (next values of `board_sequences`, one row per property — its
row lock serialises concurrent consumers) and sends `insights.room-board-changed` `{rooms: [entry…]}` with the highest
sequence to `t:{tid}:p:{pid}:board` (`hk.board.view`). The message leaves **after the commit** (`DbSession.AfterCommitAsync`,
used by `SignalRRealtimeNotifier` for every message sent inside a unit of work; a rollback sends nothing — realtime.md §6).
A business-date change resends every room. Clients resync with `GET /api/insights/room-board` on reconnect (task 2.8).

Timeline: `insights.timeline-entry-added` (the entry) with the timeline sequence to `t:{tid}:p:{pid}` (`timeline.view`), after the commit; clients catch up with `afterSequence` (realtime.md §5). `latestSequence` is read before the page and never exceeds the last entry the client received.

## 7. Data
Schema `insights`, tables above, inbox; RLS forced on all; no outbox. Migration: `dotnet ef migrations add <Name> --project src/Modules/Insights/HospitalityOS.Modules.Insights --startup-project src/Modules/Insights/HospitalityOS.Modules.Insights --output-dir Infrastructure/Migrations`.

## 8. Tests
`HospitalityOS.Modules.Insights.Tests` (HTTP + SignalR client, Testcontainers):
- Board from the owners' events: vacant/DBL/InService/None at start; check-in → occupied with stay and `Vip`; check-out → vacant and `Dirty`; OOS today → `OutOfService`; sequences grow and the board sequence is the highest.
- `arrivalToday` follows assignment, reassignment (`room-unassigned`) and check-in; `departureToday` after night audit.
- M2 `Conflict` flag for an arrival in a future OOO period, cleared by reassignment.
- Realtime: a check-in reaches the board group **in < 1 s** after the commit (best of three; isolated 52–220 ms), and the API already shows the change when the hint arrives (sent after the commit). KIT cannot read the board.
- Timeline (`TimelineTests`): TL events become entries with key, arguments (room number, VIP), actor (the receptionist), payload, ordered unique sequences, `latestSequence`; non-TL events are absent. Catch-up returns only later entries, `resetRequired` when behind by more than `limit`. Live feed reaches REC (`timeline.view`) and not HK (also 403 on the API). Payload allow-list (`TimelinePayloadTests`): every TL event has one, every field is classified, no allowed field is a guest id or free text, serialisation drops them (the check-in entry has no `guestIds`). Duplicate event id refused by the unique index; the daily job deletes an entry of 91 days and keeps one of 89. `hos_platform` reads only `tenant_id, property_id`.

## 9. Open issues / decisions
- Screens (2026-12-14): Command Center, Room Board and Ops Timeline in `libs/staff/feature-operations`, stores in
  `libs/staff/data-access-operations` (see frontend-architecture.md §6). Playwright measures a check-out in another
  session reaching the board **85 ms after the commit** (202 ms from the request; criterion < 1 s after the commit)
  and the resync after a dropped connection.
- Expected arrivals on the Command Center count rooms with an *assigned* arrival today; arrivals without a room are not
  on the board (a FrontDesk arrivals list comes with the front-desk UI, 1.13).
- Privacy dimension (DND/MUR) joins with GuestServices (v0.2).
- Rebuild command (owner, 2026-12-14) — **done in v0.4**: process mode `rebuild-insights` runs the manual property job `insights.rebuild-board` (`RebuildBoard`) for every property: room types, rooms (structure, occupancy, cleanliness), in-house stays, OOO/OOS periods, arrivals before check-in, business date and time zone from the owning modules' query contracts; privacy is kept from the board; every room gets a new sequence and the board group a full update; idempotent. The timeline is not rebuilt (its events are gone from the sources). The dev seed and the test hotel seed still write the structure rows themselves (Claude's choice, for review: switching them changes the demo snapshot and every test's start — a separate step).
- GDPR erasure/retention of task 6.3 covers the timeline (data-and-persistence.md §9).
