# Event-driven hotel: outbox, inbox and realtime without a broker

*Draft, not published. Code is quoted from the repository at tag v0.2.0.*

A guest in room 214 writes in the guest app that the air conditioning is not working. Almost at once, three things
have to happen in three different parts of the system: the request appears in the maintenance supervisor's queue, a
work order is opened for the technician, and the guest's own phone shows "Received". Thirty minutes later, if nobody
has started, the request escalates and the supervisor gets a notification. When the technician finishes, the guest's
screen changes to "Done" without a reload.

I am building Tonoz, a hotel operations system for small hotels, alone and without a budget for infrastructure. It is a
modular monolith: fourteen modules in one ASP.NET Core process, each with its own PostgreSQL schema, and no module may
touch another module's tables. Everything in the paragraph above crosses module boundaries. This post is about how
those crossings work without a message broker, what the tests found, and what the design costs.

## Why not a broker

There is one API process and one database. A broker would be another container to run, monitor and back up, and it
still would not give me the property I care about most: the event must exist if and only if the state change
committed. With a broker, "save the work order, then publish"
has a gap in the middle where a crash loses the event, and "publish, then save" has a gap where a rollback leaves an
event for something that never happened.

The transactional outbox closes that gap by not publishing at all inside the request. The event is a row, written in
the same transaction as the state change. A background processor reads committed rows and delivers them. I wrote my
own small version (ADR-0003) rather than using a framework, partly for licence reasons and partly because I wanted to
be able to explain every line of it.

## Writing the event: one transaction

Every module that publishes has an `outbox_messages` table in its own schema. The publisher refuses to run outside a
unit of work, then inserts on the same connection and transaction as the command's own writes
([OutboxPublisher.cs](https://github.com/meryemcilingir/tonoz/blob/v0.2.0/backend/src/BuildingBlocks/HospitalityOS.BuildingBlocks.Infrastructure/Messaging/OutboxPublisher.cs#L47-L57)):

```csharp
await using var command = new NpgsqlCommand(
    $"""
    INSERT INTO {MessagingSql.Quote(schema)}.outbox_messages
        (id, tenant_id, property_id, type, schema_version, payload, correlation_id, causation_id, actor_type, actor_id,
         occurred_at, status, attempts, next_attempt_at)
    VALUES (@id, @tenant_id, @property_id, @type, @schema_version, @payload, @correlation_id, @causation_id, @actor_type, @actor_id,
            @occurred_at, 'Pending', 0, @due_at);
    SELECT pg_notify('{MessagingSql.NotificationChannel}', @schema);
    """,
    session.Connection,
    transaction);
```

The `pg_notify` is the part I like most. PostgreSQL delivers a notification only when the transaction commits, so a
rolled-back command neither leaves a row nor wakes anybody up. The test `E1_rolled_back_command_publishes_nothing`
checks exactly that. Every row also carries the tenant, the property and a correlation id, so a consumer runs in the
right tenant context and the trace of one guest request can be followed across modules.

## Delivering it: claim, deliver, mark

The processor runs one loop per module outbox. A loop wakes up on the notification or, as a fallback, every five
seconds. It claims a batch in a short transaction
([OutboxStore.cs](https://github.com/meryemcilingir/tonoz/blob/v0.2.0/backend/src/BuildingBlocks/HospitalityOS.BuildingBlocks.Infrastructure/Messaging/OutboxStore.cs#L42-L55)):

```sql
WITH due AS (
    SELECT id FROM {table}
    WHERE (status = 'Pending' AND next_attempt_at <= @now) OR (status = 'Processing' AND locked_until <= @now)
    ORDER BY sequence
    LIMIT @batch_size
    FOR UPDATE SKIP LOCKED
)
UPDATE {table} AS message
SET status = 'Processing', locked_until = @locked_until, attempts = message.attempts + 1
FROM due
WHERE message.id = due.id
RETURNING message.id, message.sequence, message.tenant_id, message.property_id, message.type, message.schema_version,
          message.payload::text, message.correlation_id, message.causation_id, message.actor_type, message.actor_id,
          message.occurred_at, message.attempts
```

`SKIP LOCKED` means two processors never take the same message. The lease (`locked_until`) means a processor that dies
mid-batch does not strand its messages: they become claimable again when the lease runs out. Both cases have a test
that simulates the crash at the awkward moment. A failed delivery goes back to `Pending` with exponential backoff and
jitter; after ten attempts the message is `Failed` and waits for an operator to replay or dismiss it.

The split into one loop per outbox came from a measurement, not from theory. After a night audit, 97 events were
published in about two seconds, and the room charges in Billing were waiting behind Housekeeping's events because a
single loop walked the outboxes in a fixed order. With one loop per outbox the longest wait in Billing went from
972 ms to 40 ms. Order inside one outbox is kept; across outboxes there is none, and no consumer relies on it.

## Receiving it: the inbox

Delivery is at least once. A processor can deliver a message, commit the consumer's work, and crash before it marks
the message processed; the next claim delivers it again. So every consumer runs in its own transaction, and the first
statement of that transaction is an insert into the consumer module's inbox
([IntegrationEventDispatcher.cs](https://github.com/meryemcilingir/tonoz/blob/v0.2.0/backend/src/BuildingBlocks/HospitalityOS.BuildingBlocks.Infrastructure/Messaging/IntegrationEventDispatcher.cs#L79-L114)):

```csharp
INSERT INTO {MessagingSql.Quote(consumer.InboxSchema)}.inbox_messages (event_id, consumer, tenant_id, processed_at)
VALUES (@event_id, @consumer, @tenant_id, @processed_at)
ON CONFLICT (event_id, consumer) DO NOTHING
// … parameters …
if (await inbox.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0)
{
    return false;
}
```

If the row already exists, the consumer was done before and the delivery is skipped. If the consumer throws, the
inbox row rolls back with its work, and the retry runs it again. The key is (event, consumer), so the three consumers
of the same `service-request-routed` event (Maintenance opening a work order, Housekeeping creating a task when the
request is theirs, the Ops Timeline) succeed or fail independently. One poison consumer does not hold back the others; there is a test for that too.

The inbox makes a consumer run once. It does not make a business rule hold under concurrency. For that I use the same
idea at the domain level: the SLA sweep that escalates overdue requests runs every 30 seconds and may overlap with
itself, so each escalation level is a row whose key admits only one insert
([EscalationFeatures.cs](https://github.com/meryemcilingir/tonoz/blob/v0.2.0/backend/src/Modules/GuestServices/HospitalityOS.Modules.GuestServices/Features/EscalationFeatures.cs#L84-L92)):

```csharp
// S3: the key (tenant, request, level) admits one row; ON CONFLICT makes a repeat a no-op.
var inserted = await db.Database.ExecuteSqlAsync(
    $"""
    INSERT INTO guestservices.request_escalations (tenant_id, property_id, request_id, level, fired_at)
    SELECT {tenantId.Value}, {propertyId.Value}, {row.Id}, {level}, {now}
    WHERE EXISTS (SELECT 1 FROM guestservices.service_requests WHERE id = {row.Id} AND status IN ('Open', 'Routed', 'InProgress'))
    ON CONFLICT DO NOTHING
    """,
    cancellationToken);
```

Only the sweep whose insert changed a row publishes `request-escalated`. The test runs six sweeps concurrently
against real PostgreSQL, then more sweeps later, and finds exactly one event per level.

## Realtime: hints after the commit

The screens are live through SignalR, and the rule there is short: a realtime message is a hint, the REST API is the
truth. A message says *that* something changed and the client fetches the new state. The hint is sent only after the
transaction that changed the read model commits
([SignalRRealtimeNotifier.cs](https://github.com/meryemcilingir/tonoz/blob/v0.2.0/backend/src/Host/HospitalityOS.Api/Realtime/SignalRRealtimeNotifier.cs#L64-L72)):

```csharp
private Task SendAsync(string group, RealtimeMessage message, CancellationToken cancellationToken)
{
    ArgumentNullException.ThrowIfNull(message);
    var envelope = new RealtimeEnvelope(message.Type, message.Sequence, clock.UtcNow, correlation.CorrelationId, message.Data);

    // Inside a unit of work (e.g. an event consumer updating a read model) the hint waits for the commit, so a client
    // that refetches on receipt sees the new state; a rollback sends nothing (realtime.md §6).
    return session.AfterCommitAsync(() => hub.Clients.Group(group).SendAsync(OperationsHub.MessageMethod, envelope, CancellationToken.None));
}
```

The group name is built from the sender's tenant context, never from a parameter, so a consumer working for one hotel
cannot address another hotel's screens. On the client, every store registers two things: reload on a hint, and reload
after a reconnect, because hints sent while the phone was in a tunnel are simply gone
([guest-requests.store.ts](https://github.com/meryemcilingir/tonoz/blob/v0.2.0/frontend/libs/guest/data-access/src/lib/guest-requests.store.ts#L53-L62)):

```ts
async start(): Promise<void> {
  if (!this.listening) {
    this.listening = true;
    this.realtime.onMessage(REQUESTS_CHANGED, () => void this.loadRequests());
    this.realtime.onMessage(PRIVACY_CHANGED, () => void this.loadPrivacy());
    this.realtime.onReconnected(() => void this.reload());
    void this.realtime.start();
  }
  await this.reload();
}
```

This costs an extra request per hint. In return there is no client-side event replay, no gap detection and no state
that can drift from the database. The end-to-end tests set a flag on the guest's page and check at the end that the
page was never reloaded while it followed the request from "Received" to "Done".

## Lesson 1: "Eventually" returned the last response instead of failing

Asynchronous consumers make tests wait. My integration tests use a small helper that polls until a condition holds
([Eventually.cs](https://github.com/meryemcilingir/tonoz/blob/v0.2.0/backend/tests/HospitalityOS.IntegrationTests.Shared/Eventually.cs#L14-L23)):

```csharp
while (true)
{
    var value = await probe();
    if (done(value) || watch.Elapsed > limit)
    {
        return value;
    }

    await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken);
}
```

Look at the timeout branch: it returns the last value. It does not throw. For a while that was harmless. Then the
check-out tests started failing now and then on CI with a `KeyNotFoundException` when reading `id` from a response in
the arrange step. I read it as "check-in sometimes answers without a body", made the arrange step assert the check-in
status, and moved on. The next failure had a successful check-in.

The real cause was one line further down. The arrange step waited for Billing to open the folio, which Billing does
from the check-in event. On a loaded runner that took more than 20 seconds. `Eventually` gave up quietly and handed
back the last answer, a 404, and the test then read `id` from the 404's body. A slow consumer showed up as a missing
key in a different place. The fix was a longer wait and an assertion right where the wait ends
([CheckOutTests.cs](https://github.com/meryemcilingir/tonoz/blob/v0.2.0/backend/tests/Modules/HospitalityOS.Modules.FrontDesk.Tests/CheckOutTests.cs#L165-L167)):

```csharp
// Billing opens the folio from the check-in event: on a loaded runner that has taken more than 20 s (known-flaky list).
var folio = await Eventually.UntilAsync(() => hotel.Desk.GetJsonAsync($"/api/folios?stayId={stay}", Token), response => response.Status == HttpStatusCode.OK, Token, TimeSpan.FromSeconds(60));
Assert.True(folio.Status == HttpStatusCode.OK, $"The folio of the stay was not opened within 60 s: {folio}");
```

What I took from it: in an event-driven system the interesting failures are timing failures, and a waiting helper that
fails silently moves the error away from its cause. Every wait now ends in an assertion that names what did not
happen. The better fix is to make the helper throw on timeout, and that change is still open.

## Lesson 2: 21 isolation checks passed for the wrong reason

Every endpoint is covered by a tenant isolation suite: it signs in as hotel A and calls the endpoint with hotel B's
ids. Any answer that is not a leak counted as a pass. In a review, the question came up which of those passes had
actually reached the code that must refuse hotel B. A 400 from a validator, a 401 or a 415 also "does not leak", but
it proves nothing, because the request never got that far.

So the rule changed: a check passes only on a success or on a refusal the application itself gave, with an error code
([EndpointIsolationSuite.cs](https://github.com/meryemcilingir/tonoz/blob/v0.2.0/backend/tests/HospitalityOS.TenantIsolationTests/Endpoints/EndpointIsolationSuite.cs#L244-L249)):

```csharp
private static readonly HashSet<string> _gateCodes = new(StringComparer.Ordinal)
{
    "auth.unauthenticated",
    "auth.permission_denied",
    "tenant.context_missing",
};
```

Gates like these, and every status that comes before the handler, now fail the check. The day the rule went in,
21 checks that had been green turned red: 15 answered 400 because the suite sent bodies or query strings no validator
would accept, 2 answered 401 because they signed in with made-up credentials, and 4 SignalR checks answered 400 or 405
because they called the hub without negotiating a connection. None of them was a leak. All of them were blind spots.
The suite now fills in realistic values, signs in with real credentials and speaks the SignalR protocol; in v0.2.0 it
runs 181 checks, all of which reach the tenant check.

The realtime hubs were among the blind spots. A test that passes for the wrong reason is worse than no test, because
it stops you from looking.

## Trade-offs

- **Latency is "usually under a second", not a guarantee.** The notification wakes the loop right after the commit;
  when a notification is lost (the listening connection dropped), the five-second poll catches up. Retries back off up
  to ten minutes. For a hotel that is fine. It would not be fine for trading.
- **One transaction per delivery is the unit cost.** In the night audit measurement it was about 39 ms per event end
  to end on my laptop. I declined batching deliveries into one transaction because it would make one bad message fail
  its neighbours.
- **No order across modules.** Two events about the same room from two modules can be handled in either order.
  Consumers must not rely on it. I check that for every new projection, and it is the kind of rule that is easy to
  forget.
- **Single instance is a correctness requirement, not just a cost choice.** With several API instances, two processors
  could apply events of the same outbox out of order to a projection, and the in-memory virtual clocks of the demo's
  Hotel Day Simulator would differ per instance. Both are documented; both have to change before a second instance.
- **The processor reads across tenants.** It claims messages through a separate platform database role that row-level
  security does not restrict. Consumers run as the normal application role with the message's tenant restored, but
  that role is a privileged path I have to guard.
- **I own the code and its bugs.** About 1,200 lines of messaging code including comments, covered by failure tests (crash before delivery, crash
  mid-batch, poison message, duplicate delivery). A framework would bring features I do not use; a broker would bring
  infrastructure I cannot afford. The interfaces are small enough that either could replace this later.
- **The table is the queue.** Processed rows are deleted after seven days. The outbox holds the operational history I
  need to replay a failure, not the audit trail; that lives elsewhere.

## What I would do the same way again

Write the event in the state change's transaction, make every consumer idempotent with an inbox row, send hints only
after the commit, and let clients refetch. None of it is new, and all of it can be tested against real PostgreSQL on
every push. Both lessons above came from those tests.
