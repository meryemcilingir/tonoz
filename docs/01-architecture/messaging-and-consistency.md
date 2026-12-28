# Messaging and Consistency

## 1. Consistency model

| Kind of operation | Consistency | Mechanism |
|---|---|---|
| Inside one module (one aggregate or several in the same module) | Strong | One DB transaction |
| Inventory and room assignment | Strong | Optimistic concurrency on inventory rows + `EXCLUDE` constraint (see `data-and-persistence.md`) |
| Folio postings | Strong per folio; idempotent per source | Unique `(source_type, source_id)` |
| Stay lifecycle: check-in, walk-in, extension, room move, check-out | Strong across FrontDesk and Reservations (Billing at check-out) | **Atomic stay operations** (ADR-0016, supersedes ADR-0004) |
| Everything else across modules | Eventual (< 2 s p95 in demo) | Integration events via outbox |

### Atomic stay operations (ADR-0016; superseded ADR-0004)
Modules live in separate schemas of the **same** database, so a shared transaction is technically trivial — and dangerous, because it quietly couples modules. It is therefore allowed only for an explicit list:

| Operation | Modules | Why atomic |
|---|---|---|
| `CheckIn` | FrontDesk + Reservations | A stay exists exactly when its reservation is `InHouse`; otherwise a checked-in reservation could be cancelled and its room re-sold |
| `WalkIn` | FrontDesk + Reservations | Reservation, inventory (R1), assignment (R6) and stay are created together; no oversell, no half-done walk-in |
| `ExtendStay` | FrontDesk + Reservations | The added nights' inventory, the assignment and the expected departure move together (F4) |
| `MoveRoom` | FrontDesk + Reservations | The stay's room and the assignment segments must never disagree; a failed move must not leave a guest without a room |
| `CheckOut` | FrontDesk + Billing | A stay must never be checked out with an open, unpaid folio, and a closed folio must never belong to an in-house stay |

Implementation: the FrontDesk handler opens the transaction; `IReservationsApi` (check-in, walk-in, extension, room move) and `IBillingApi.CloseFolioForCheckOut` are contract methods that enlist in the ambient transaction by sharing the same `NpgsqlConnection`/`DbTransaction` (EF Core `UseTransaction`). The FrontDesk business date is passed explicitly to every such method. Adding an operation to this list requires a new ADR.

### Orchestrated processes
Night audit, Concierge, Automation and Simulation call other modules' public commands **as separate transactions**. Each step is idempotent and the process is resumable:

Night audit steps (minimal, v0.1): `1. Lock business day (Auditing)` → `2. Mark no-shows (Reservations)` → `3. Emit RoomChargeDue per in-house stay` → `4. Snapshot daily figures` → `5. Advance business date`. Step results are stored on `NightAuditRun`; re-running skips completed steps.

## 2. Events

- **Domain events**: raised by aggregates, handled in-process inside the same transaction (module-internal reactions).
- **Integration events**: public contracts in `X.Contracts/IntegrationEvents`, written to the module's outbox in the same transaction, delivered asynchronously.

Catalog and envelope: `docs/02-domain/domain-events.md`.

## 3. Outbox (minimal by design — ADR-0003)

Table per module schema: `outbox_messages`

| Column | Notes |
|---|---|
| `id` (uuid v7) | Event id; time-ordered |
| `tenant_id`, `property_id` | Context to restore |
| `type`, `schema_version` | e.g. `frontdesk.stay-checked-in`, `1` |
| `payload` (jsonb) | Serialised event |
| `correlation_id`, `causation_id` | Tracing chains (also used for automation loop protection) |
| `occurred_at` | |
| `status` | `Pending` · `Processing` · `Processed` · `Failed` |
| `attempts`, `next_attempt_at`, `last_error` | Retry state |
| `actor_type`, `actor_id` | Who caused it (`Staff` + user id, `System`, …) |
| `locked_until`, `processed_at` | Claim lease of the processor; completion time |
| `sequence` (identity) | Monotonic per outbox table; used by realtime resync |

**OutboxProcessor** (`BackgroundService`):
1. Poll each module's outbox: `SELECT … WHERE status='Pending' AND next_attempt_at <= now() ORDER BY sequence LIMIT 100 FOR UPDATE SKIP LOCKED` (safe if a second instance ever runs).
2. For each message, restore tenant context and dispatch to all registered consumers (each consumer handled independently, see inbox).
3. Success → `Processed`. Failure → `attempts++`, `next_attempt_at = now + min(2^attempts × 1 s, 10 min) + jitter`.
4. After `MaxAttempts` (default 10) → `Failed`; visible in the admin "Failed events" screen with **Replay** and **Dismiss (audited)**.
5. Processed rows are deleted after 7 days by a cleanup job; the Ops Timeline keeps its own projection.
6. `LISTEN/NOTIFY` wakes the processor immediately after commit to keep latency low; polling is the fallback.

**Current state (task 0.8):**
- Contracts: `IIntegrationEvent` (static `EventType`, `SchemaVersion`; the record holds the data only),
  `IIntegrationEventPublisher`, `IIntegrationEventHandler<T>` with `IntegrationEventContext` (the envelope) in
  BuildingBlocks. A module registers with `AddModuleMessaging(schema, hasOutbox, consumerAssembly)`; its migration calls
  `CreateOutbox(schema)` / `CreateInbox(schema)` (`MessagingSql`, both tables tenant-scoped with forced RLS, not in the
  EF model). An event's type prefix (`frontdesk.` …) is its outbox schema.
- Publish (E1, E4): the publisher inserts the row on the unit of work's connection and transaction (fails outside a
  tenant unit of work) with tenant, property, correlation and causation (from `ICorrelationContext`), actor
  (`Staff` + user id, or `System`), `occurred_at` and `next_attempt_at` from `IClock`, and `pg_notify('hos_outbox', schema)`,
  which PostgreSQL delivers only on commit.
- Claim: the processor connects as **`hos_platform`** (BYPASSRLS, ADR-0012) and, per registered outbox, runs one short
  transaction `WITH due AS (SELECT … WHERE (status = 'Pending' AND next_attempt_at <= now) OR (status = 'Processing' AND
  locked_until <= now) ORDER BY sequence LIMIT n FOR UPDATE SKIP LOCKED) UPDATE … SET status = 'Processing',
  locked_until = now + lease, attempts = attempts + 1`. A processor that dies leaves `Processing` rows that become
  claimable when the lease (default 1 min) ends. A processor that **stops** (deploy, restart) hands back what it claimed
  and has not finished at once — `Pending`, due as before, the interrupted attempt not counted — so the next processor
  takes it without waiting for the lease; a consumer that had already committed skips it (inbox). A failed attempt is
  recorded even while stopping. (Found through the FrontDesk test flake "folio not opened within 60 s", 2026-12-26.)
- Handle (T4, E2): each consumer of the event runs in its own DI scope with the message's tenant, property, correlation
  and causation (= this event's id) restored, in a normal **`hos_app`** unit of work: `INSERT … inbox_messages … ON
  CONFLICT DO NOTHING` first (no row → already handled → skipped), then the handler, then commit. Events published by
  a consumer carry the handled event as causation.
- Outcome: all consumers succeeded or skipped → `Processed` (`processed_at`); otherwise `Pending` again at
  `now + min(1 s × 2^(attempt−1), 10 min)` + up to 20 % jitter with `last_error`; after `MaxAttempts` (10) → `Failed` (E3).
  Successful consumers are not re-run on a retry (inbox).
- `OutboxProcessorService` (background) runs **one loop per module outbox** (since 2026-12-15, performance-measurements.md
  §1): each loop drains its own outbox, then waits for a notification naming its schema (one `LISTEN hos_outbox`
  connection fans the `pg_notify` payload out to the loops) or up to `PollInterval` (5 s). A slow consumer or a
  failing outbox therefore holds back only its own module's events; a loop that throws logs, waits `PollInterval` and
  restarts, the others go on. Order within an outbox is unchanged (one loop, `sequence` order); there was and is no
  order across outboxes. Consumers of one module can now run concurrently for events of different outboxes: they
  already had to tolerate this (a second API instance, retries), and optimistic-concurrency conflicts end in a retry.
  Messages are still delivered one at a time (no batch delivery).
  Settings: `Messaging:Outbox` (`Enabled`, `PollInterval`, `BatchSize`, `MaxAttempts`, `LeaseDuration`, `BaseBackoff`,
  `MaxBackoff`, `MaxLag`).
- Failed events: `GET /api/outbox-messages` (failed, oldest first) and `POST /api/outbox-messages/{id}/replay`
  (`Failed` → `Pending`, attempts reset; 404 unknown, 409 not failed), permission `platform.outbox.manage`, served with
  `hos_platform` (no tenant unit of work). Dismiss (audited) is not built yet. Processed rows older than 7 days are
  deleted by the maintenance service (task 0.11b, ADR-0014).
- Readiness check `outbox`: `Degraded` (HTTP 200) when a due message waits longer than `MaxLag` or failed messages
  exist; never `Unhealthy`.
- `sequence` is an identity column **per outbox table** (not one sequence per database; owner decision 2026-12-12):
  monotonic per module. Realtime catch-up does not use it — the Ops Timeline assigns its own sequence (realtime.md §4).
- No module publishes yet; the first event adds `CreateOutbox` to its module's migration.

**Versioning**: `schema_version` on every event; only additive, backward-compatible changes; a breaking change means a new event type name (e.g. `…-v2`) published in parallel until consumers move. No upcasting framework.

**Why not Wolverine / MassTransit**: licensing (MassTransit v9) and learning value. ~500 lines of well-tested code with explicit limits is explainable end to end in an interview. The interfaces (`IIntegrationEventPublisher`, `IIntegrationEventHandler<T>`) allow swapping later.

## 4. Inbox

Table per consuming module: `inbox_messages (event_id, consumer, tenant_id, processed_at)` with `PRIMARY KEY (event_id, consumer)` and forced RLS on `tenant_id`; `consumer` is the handler's full type name.

The consumer's work and the inbox insert happen in **one transaction**; a duplicate delivery fails the insert and is skipped. This gives effectively-once processing on top of at-least-once delivery.

### Lock ordering

Outboxes are processed independently (one per module), so consumers of **different** events for the **same** rows run
in parallel, each in its own transaction (inbox insert + work). Two transactions that lock the same rows in different
orders deadlock (PostgreSQL `40P01`; one of them is rolled back and retried). The retry is a safety net, not the design:

- **One lock first.** A consumer that writes a shared read model takes a single, well-known row lock **before its first
  write — and before any read that decides a write** (read-then-insert) — and only then touches other rows. Every writer
  of that model takes the same lock first, so the writers are serialised and can never hold row A while waiting for row
  B in the opposite order.
- **Several rows in one statement or batch:** lock or update them in key order (`ORDER BY id … FOR UPDATE`; EF Core's
  `SaveChanges` orders the commands of a batch by key).
- **Keep it short:** no network calls, no waiting on another module inside the transaction.

**Room Board (Insights, 2026-12-16).** Every board consumer's first database operation is `Board.LockAsync`: the row
lock of the property's `insights.board_sequences` row (an upsert that leaves the value unchanged). Before it, a
cleanliness change (Housekeeping's outbox) wrote `board_rooms` for room X and then waited for the sequence row, while a
check-out (FrontDesk's outbox) held the sequence row and wanted room X for its new sequence number — a `40P01` seen in
the demo seed. Taking the sequence row first also closed two read-then-insert races (the property's business date and a
room's first row: `23505`). Regression test: `BoardLockOrderTests` runs cleanliness changes, check-outs and a night
audit's business-date change of one property concurrently, 60 rounds, and asserts no `40P01` and no other error (97
deadlocks without the lock).

## 5. Correlation and causation

- `CorrelationId`: one per user action/request; flows through all resulting events, commands, logs and spans.
- `CausationId`: id of the event/command that directly caused this one.
- Automation uses the causation chain length as `Depth` for loop protection (AU2). Since task 5.2 (ADR-0035): every event an automation's action publishes carries `actor_type = Automation` and the execution id as `actor_id` (scoped `AutomationActor`, read by the outbox publisher); a consumer handling such an event passes it on to what it publishes, so the chain survives a request being routed to a task or a work order. The next execution's depth is its parent's + 1 and its chain the parent's rules.

## 6. Idempotency

| Where | How |
|---|---|
| HTTP commands creating money/inventory/orders | `Idempotency-Key` header (required for those endpoints); table `idempotency_records (tenant_id, key, request_hash, response, status, expires_at)`; same key + different hash → 422; in-flight duplicate → 409 |
| Event consumers | Inbox |
| Folio postings | Unique `(source_type, source_id)` |
| Night audit steps | Step state on `NightAuditRun` |
| AI tool executions | Key = `concierge:{conversationId}:{toolInvocationId}` |
| Automation actions | Key = `automation:{executionId}:{actionIndex}` |
| Simulation | Deterministic ids from seed + step number |

**Current state (task 0.9, rule E5):**
- A command opts in with `IIdempotentCommand` (BuildingBlocks). The key comes from the scoped `IdempotencyKey`: the
  `Idempotency-Key` header for HTTP (middleware after authorization; 1–128 visible ASCII characters, else 400
  `idempotency.key_invalid`), or set by an orchestrator for its steps. A marked command without key → 400
  `idempotency.key_required`. Unmarked commands ignore the header.
- `IdempotencyBehavior` runs **inside** the command's transaction: `pg_try_advisory_xact_lock` on (tenant, key) —
  not obtained → 409 `idempotency.request_in_progress` (no waiting); expired records of the key are deleted; an existing
  record with another request type or SHA-256 of the request JSON → 422 `idempotency.key_reused`; the same request → the
  stored result is returned without calling the handler (`Idempotent-Replayed: true`). Otherwise the handler runs and
  a successful result is inserted in the same transaction (expires after 24 h, from `IClock`). A failure rolls back and
  stores nothing, so the key may be retried.
- Table `idempotency.idempotency_records (id, tenant_id, key, request_type, request_hash, response jsonb, created_at,
  expires_at)`, unique `(tenant_id, key)`, forced RLS. There is no `status` column: a record exists only for a
  committed command, and "in flight" is the advisory lock. Expired rows are deleted hourly by the maintenance service
  (task 0.11b) and lazily when their key is reused.
- The result value must round-trip through System.Text.Json (it is stored as JSON and deserialised on replay).

## 7. Failure scenarios (designed and tested)

| Scenario | Expected behaviour | Test |
|---|---|---|
| Process crashes after commit, before publish | Message stays `Pending`, published after restart | Integration test kills processor mid-batch |
| Consumer throws transiently | Retries with backoff, eventually processed once | Flaky consumer test |
| Consumer throws permanently | `Failed`, visible, replayable; other consumers unaffected | Poison message test |
| Same event delivered twice | Second delivery skipped by inbox | Duplicate delivery test |
| Two processors running | `SKIP LOCKED` prevents double processing | Parallel processor test |
| One module's consumer is slow or its outbox fails | Only that outbox waits; the other outboxes are delivered | `A_slow_consumer_holds_back_only_its_own_outbox`, `A_failing_outbox_does_not_stop_the_other_outboxes` |
