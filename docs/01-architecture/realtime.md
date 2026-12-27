# Realtime (SignalR)

## 1. Principle: events are hints, the API is the truth

A SignalR message tells a client *that* something changed and carries enough data to update the screen optimistically. The REST API remains the source of truth. After any reconnect or gap, the client re-fetches state. This keeps clients correct on flaky hotel Wi-Fi and mobile networks.

## 2. Hubs

| Hub | Clients | Auth |
|---|---|---|
| `OperationsHub` (`/hubs/ops`) | Staff app | Staff JWT (via `access_token` query string for WebSockets) |
| `GuestHub` (`/hubs/guest`) | Guest PWA | Guest JWT (exchanged for the guest access token, ADR-0022; `access_token` query string for WebSockets) |

Hubs are **server → client only** for business data. Clients never send business commands over SignalR; they use REST (validation, idempotency, permissions in one place).

## 3. Groups

Built on the server from claims at connection time (T3). Clients cannot join arbitrary groups.

| Group | Members | Examples of messages |
|---|---|---|
| `t:{tid}:p:{pid}` | All staff of a property with `timeline.view` | Ops Timeline entries |
| `t:{tid}:p:{pid}:d:{department}` | Staff of a department | New HK task, new work order, KDS ticket |
| `t:{tid}:p:{pid}:board` | Users with `hk.board.view` | Room board cell changes |
| `t:{tid}:p:{pid}:u:{userId}` | One user (all devices) | Assignment to me, notification |
| `t:{tid}:p:{pid}:stay:{stayId}` | Guest devices of a stay | Order status, request status, concierge replies |

Group membership is re-evaluated on reconnect (role changes take effect then; revocations also force-disconnect via a `UserAccessChanged` event).

**Current state (task 0.11):** `OperationsHub` (Host, `/hubs/ops`) has no client-callable methods. `OnConnectedAsync`
restores the connection's principal (`ScopePrincipal`) and tenant context from the token (`TenantClaims`, the same rules
as the HTTP middleware), resolves the caller's permissions (`IPermissionResolver`, i.e. active membership and an active
property of the tenant) and joins `t:{tid}:p:{pid}:u:{userId}` always, `t:{tid}:p:{pid}` with `timeline.view` and
`t:{tid}:p:{pid}:board` with `hk.board.view`. A token without `tid`/`pid`, or without any permission in the active
property, gets its connection aborted; anonymous or tenant-less callers cannot even negotiate (401/403). Department and
stay groups follow with Housekeeping/Maintenance and the guest hub; the `UserAccessChanged` force-disconnect follows
with role management. `IRealtimeNotifier` (BuildingBlocks) has `NotifyPropertyAsync`, `NotifyBoardAsync`,
`NotifyUserAsync`: the group is built from the **sender's tenant context** — there is no parameter for a tenant or
property, so a consumer of tenant A cannot address tenant B (T3 by construction); without a tenant context it throws.
Group names: `BuildingBlocks.Realtime.RealtimeGroups`.

## 4. Message shape

```json
{
  "type": "housekeeping.room-cleanliness-changed",
  "sequence": 184223,
  "occurredAt": "2026-12-12T09:31:02Z",
  "correlationId": "…",
  "data": { "roomId": "…", "state": "Clean" }
}
```
`sequence` is **not** the outbox sequence: outbox sequences are monotonic per module outbox only (task 0.8, owner
decision 2026-12-12). The Ops Timeline projection (Insights) assigns its **own** monotonic sequence to every entry it
stores, and client catch-up (`afterSequence`, §5) uses that number. Messages of other streams (room board, my tasks)
carry the sequence of their read model where one exists, otherwise none; they are always resynced by a full reload on
reconnect. The sequence orders messages and enables incremental catch-up; it is **not** used to detect gaps within a
stream — gaps are handled by resyncing on reconnect.

## 5. Resync protocol

1. Client stores `lastSequence` per stream (board, my tasks, timeline…).
2. On reconnect (`onreconnected`) the client calls the stream's REST endpoint (e.g. `GET /api/insights/room-board`) and replaces its state.
3. Timeline supports `GET /api/insights/timeline?afterSequence=…` for incremental catch-up with the timeline's own sequence (bounded; falls back to full reload if too old).
4. UI shows a subtle "Reconnecting…" / "Synced" indicator — this is also visible polish in the demo.

## 6. Delivery pipeline

```
Commit (state + outbox) → OutboxProcessor → consumer(s) update read models
                                        → RealtimeNotifier → IHubContext.Clients.Group(...)
```
Realtime notifications are sent **after** read models are updated, so a client that refetches on receipt sees the new state.

## 7. Scale-out (designed, not implemented)

Single instance in all v0.x releases. For multiple instances: Redis backplane (`AddStackExchangeRedis`) and sticky sessions or Azure SignalR-like service. Nothing in the design depends on in-memory connection state beyond the hub itself.

**Known limitation — order of board messages with several API instances (owner, 2026-12-15).** Every instance runs
its own outbox processor; they claim different messages of the same outbox at the same time. Two consequences:

- *Hints can arrive out of order.* Instance A commits board sequence 41 and instance B sequence 42; their after-commit
  sends travel through the backplane independently, so a client may receive 42 before 41. The client is safe for the
  board — `mergeRooms` applies an entry only when its sequence is higher than the room's current one, so the late 41
  is dropped for that room — and the timeline sorts by its own sequence. A screen can still briefly show a state that
  is one hint behind until the next hint or the resync after a reconnect.
- *Projections can apply events out of order.* Two events about the same room (e.g. a check-out and the room's
  cleanliness change) may be handled by different instances in reverse order. Insights' consumers upsert the state an
  event carries, so the older event could overwrite the newer one in the read model — not only on the screen.

Before more than one instance runs: route the consumers of a property's events to one processor (lease per
tenant/property partition, or per-aggregate ordering keys in the outbox), or make the projections compare an event
version/`occurred_at` per room before writing. Until then the single-instance setup is a correctness requirement,
not only a cost choice.

**Department and user groups (tasks 2.2, 2.4, 2.7):** a connection joins `…:d:housekeeping` with `hk.tasks.execute` or
`hk.tasks.assign`, `…:d:maintenance` with `workorders.execute` or `workorders.assign` (`IRealtimeNotifier.NotifyDepartmentAsync`),
and always its user group. Messages: `housekeeping.tasks-changed`, `maintenance.work-orders-changed` (department hints, the
screens reload through the API) and `notifications.created` (user group). All leave after the commit.

**Guest services and stay groups (task 3.3, ADR-0026):** a staff connection with `requests.manage` joins
`…:d:guestservices` and receives `guest-services.requests-changed` `{requestId}` and `guest-services.privacy-changed`
`{roomId}`. Guests connect to **`/hubs/guest`** (guest JWT scheme only, `guest.requests.view`); the connection joins exactly
one group, `t:{tid}:p:{pid}:s:{stayId}`, taken from the token's `stay` claim, and receives the same hints for its own
stay (`IRealtimeNotifier.NotifyStayAsync`). Hints only; a token revoked later keeps a connection that receives hints, but
every reload goes through the API, which answers 401.

**Dining (task 3.4, ADR-0027):** a staff connection with `orders.view` joins `…:d:dining` (kitchen display, runner list) and
receives `dining.orders-changed` `{orderId, status}`; the order's guest receives the same hint in its stay group.
`dining.menu-changed` goes to the property group when an item is switched off or stock changes (the guest menu reloads).
`concierge.chat-changed` (task 4.8) goes to the stay group when an action the guest confirmed finished or reception approved or declined a chat order: the guest app reloads its chat.
Task 3.5 (Billing): `billing.folio-changed` `{folioId, stayId}` goes to the stay group (the guest's **My bill**) and to the property group (the open stay page reloads its folio) after every automatic posting and the check-out's close; `billing.late-charges-changed` `{stayId}` goes to the property group (late charges list, F&B report).

**After the commit (task 2.5):** `SignalRRealtimeNotifier` hands every message sent inside a unit of work to
`DbSession.AfterCommitAsync`: it leaves after the commit, never after a rollback; outside a unit of work it leaves at once.
A failing send does not fail the committed work (hints are best effort). The first stream is the Live Room Board:
`insights.room-board-changed` `{rooms: [entry…]}` to the board group, `sequence` = the board's own sequence (insights.md §6).
The Ops Timeline (task 2.6) sends `insights.timeline-entry-added` to the property group with the timeline's sequence;
`GET /api/insights/timeline?afterSequence=` is the catch-up (`resetRequired` → full reload).

Client method: `message`, payload `RealtimeEnvelope` (`type`, `sequence`, `occurredAt`, `correlationId`, `data`).
Authentication: the staff JWT in the `Authorization` header, or as `access_token` query parameter for WebSockets —
accepted only on `/hubs/*`. The hub endpoints declare `RequireTenantWithoutPermission` (pinned exemption). The query
parameter's value is redacted from request logs (Serilog enricher, also for ASP.NET Core's hosting log) and from the
request span's `url.query` (task 3.1, `SecretRedactionTests`); `/hubs/guest` accepts only guest JWTs (ADR-0022).

## 8. Testing
- Integration test with two `HubConnection`s from different tenants: tenant B never receives tenant A messages.
  **Built (task 0.11):** `HospitalityOS.TenantIsolationTests/RealtimeTests` — real users and JWTs, SignalR client over
  the in-process server (long polling): both directions of T3, permission-based groups and the user group, no
  client-callable group join, no connection without membership, 401/403 at negotiate, notifier fails closed.
- Reconnect test: drop connection, publish events, reconnect → client state equals server state.
