# 0026. Guest requests: real-minute SLA, a locked per-stay limit, early check-in through a Reservations query

- Status: Accepted
- Date: 2026-12-25

## Context
Task 3.3 starts GuestServices: requests from the guest app and staff, routing (S6), SLA and escalation (S1–S3), the
privacy dimension (DND/MUR) with Housekeeping's reactions (H4), and two owner additions — housekeeping tasks created by
requests and a higher cleaning priority for rooms promised to an early check-in. Four questions had more than one
reasonable answer, and one needed a new synchronous dependency.

## Decision (owner, 2026-12-25)
1. **SLA clock in real minutes.** `DueAt` is the creation instant plus the policy's minutes (UTC); the business date, the
   property's time zone and daylight saving never move it. Screens show it in local time. Working hours that pause the
   clock per department are recorded as a future option (open-questions Q24).
2. **Escalation is idempotent in the database.** A scheduled sweep (property job, every 30 s; the scheduler gained a
   per-job interval) marks a breach with a conditional update and fires a level by inserting into
   `request_escalations`, whose primary key is (tenant, request, level). Only the statement that changed a row
   publishes; concurrent or repeated sweeps cannot fire a level twice (S3), also not after a reopen.
3. **Per-stay limit counted under a lock.** 5 guest requests per 15 minutes and 10 open per stay; the handler inserts the
   stay's gate row if missing, locks it (`FOR UPDATE`), counts and inserts in one transaction, so two concurrent requests
   cannot both pass. Staff requests are not limited. The guest sees a localised message (429 with a code and
   `Retry-After`).
4. **Early check-in is a service request.** Staff record it for an arriving reservation; it is routed to Housekeeping,
   which adds a bonus to the task of the room the reservation line holds now — computed when the list is read, so it
   appears when a room is assigned and moves with a reassignment. To validate the reservation, GuestServices calls a
   new **query** `IReservationsApi.GetArrivalAsync` (status, arrival date, lines and their rooms; no booker data, run
   inside the tenant under RLS). New synchronous edge **GuestServices → Reservations**; Reservations does not depend on
   GuestServices, so the graph stays acyclic.
5. **DND does not interrupt work.** A started cleaning task continues and shows DND live; the housekeeper may "leave and
   come back later" (audited deferral). Not-started stayovers are deferred and resume when DND ends; a stayover still
   deferred at the end of the business date expires under H6.
6. **Guests get a realtime channel of their own**: `/hubs/guest`, guest scheme only, one group — the token's stay.

## Consequences
- The SLA and escalations are testable with a fixed clock and give the same answer on a DST day or across a night audit.
- The database, not timing, guarantees S3 and the per-stay limit; both have concurrency tests (break attempts).
- Housekeeping keeps local copies (privacy, early check-ins) fed by events; it never calls GuestServices.
- Notification recipients are named by permission in the escalation event, so Notifications stays generic.

## Alternatives considered
- Wall-clock SLA with quiet hours: more configuration and DST edge cases for no v0.2 need (kept as Q24).
- ASP.NET Core rate limiter per stay: in memory, lost on restart and per instance.
- Early check-in as a reservation flag: no SLA, not in the requests queue; a local copy of arrivals in GuestServices:
  more tables and eventual consistency right after booking; a FrontDesk pass-through query: FrontDesk would only relay.
- Pausing the task on DND: interrupts a housekeeper mid-room; the owner preferred the housekeeper's decision.
