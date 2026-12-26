# 0032. Hotel Day Simulator: a virtual clock per demo tenant, scenarios through the real endpoints

- Status: Accepted
- Date: 2026-12-26

## Context
Task 3.11 (owner brief, 2026-12-26): three scenarios, a virtual clock per demo tenant, speed control, a deterministic
replay test and a nightly CI run; the scenarios use the v0.2 features so the demo shows a living hotel. The virtual clock
exists only in demo tenants and can never be enabled in Production. Break attempts: two demo tenants at different speeds
never affect each other's clocks; replaying the same seed twice gives identical results; a simulator action can never
reach a non-demo tenant. demo-and-simulation.md §6 already planned "`IClock` resolves virtual time for demo tenants under
simulation". Choices marked ◆ are Claude's (unattended run).

## Decision
1. **Per-tenant clock behind `IClock`.** Where demo sandboxes exist (`Demo:Enabled`: Development, Testing, Demo — never
   Production, nor a process mode) the application's `IClock` is a `TenantAwareClock` over the platform clock: inside a
   flow whose tenant (`AmbientTenant`, an `AsyncLocal` set with the scope's `TenantContext`) has a timeline in
   `DemoClocks`, it answers that tenant's virtual time; everywhere else platform time. Business code is unchanged — SLAs,
   escalations, order timeouts, audit and events of a simulated hotel all run on its clock.
2. **Platform time where another flow checks the instant** ◆: access tokens (staff and guest), signed file links, the
   sandbox's expiry and the outbox's due time use the new `PlatformClock` (the `IClock` underneath; identical without a
   simulator). An event's `occurred_at` stays on the tenant's clock.
3. **Timelines** (`DemoClocks`, in memory ◆ — single instance, sandboxes live 3 h): anchor + speed (1, 10, 60; 0 =
   paused). Every change re-anchors at the current virtual instant, so a tenant's time is monotonic; it never falls behind
   platform time (a long pause catches up with it) ◆. Each change replaces exactly one tenant's entry.
4. **Scenarios** ◆ are C# step lists (not YAML): "Busy morning", "Room service evening", "Broken AC", each step at a
   virtual minute, acting through the **real HTTP endpoints** as the sandbox's seeded staff (new Identity contract
   `IDemoActorSessions`, the demo role switch's path) or as in-house guests (check-in QR → guest token, as the guest app).
   Permissions, validation, idempotency keys and the outbox apply exactly as for people. The seed chooses the guests from
   the stays sorted by room — never the demo guest's stay ◆. **Amended 2026-12-26 (owner):** the simulator never checks
   out, moves or changes the demo guest's stay. That stay is pinned by id (`DemoGuestStays`; stored in the
   database, `platform.demo_guest_stays`, a Platform registry table beside the sandboxes, deleted with its tenant — so
   an API restart never pins another stay; owner, 2026-12-26) the first time the guest QR is issued or a run starts — the first in-house stay by room number — and stays
   pinned while it is in house, so other check-ins and check-outs never shift it; every step works only on the other
   stays (reception's departures included), and a run whose stay list cannot be read, or that has guests in house but no pin, does not play (fail closed).
   Pinned once, a stay moves only when it has left the house, and only from the stay the caller saw leave (two callers
   at once end with one pin).
5. **Boundary (T6).** A run starts only for a tenant Platform confirms as the hotel or sibling of a live sandbox
   (`IDemoSandboxAccess.IsLiveDemoTenantAsync`, new); Identity again refuses an actor session for any other tenant, before
   a user is looked up. The visitor's endpoints `/api/demo/sandboxes/{id}/simulation` (status, start, speed, finish now,
   stop) are authorised by the demo token and act on that sandbox's hotel only ◆.
6. **Determinism.** Same template + same scenario + same seed → the same sequence of commands and the same outcomes
   (status codes and room numbers; never ids or times). "Finish now" plays the remaining steps at once, the clock jumping to
   each step's time — the pull-request test replays every scenario twice that way; the nightly workflow plays them at 60×
   through the timed loop and compares with a jumped replay.
7. **Apps follow the hotel's clock** ◆: responses in a simulated tenant carry `X-Hotel-Time`; the staff and guest apps
   correct their countdowns by it.

## Consequences
- Positive: the demo hotel lives (requests escalate, orders time out, charges post) without a second code path; the same
  scenarios are smoke tests; Production cannot even resolve a timeline.
- Negative: after an API restart a simulated hotel continues on platform time (its records may lie up to a few hours
  ahead); a visitor acting during a run can change outcomes (by design). Responses carry one more header in demo hosts.
- **Single instance only (owner, 2026-12-26).** The timelines (`DemoClocks`) and the runs (`ScenarioRuns`) live in the
  API process's memory (the demo guest's pinned stay does not: it is in the database), so they assume exactly one API instance: a second instance would answer a simulated hotel's
  requests on platform time and could not see or control its run. Before the demo host runs more than one API instance,
  the timelines (anchor, virtual anchor, speed per tenant) and the run state move to the database, read by every
  instance — a decision for that change, with its own ADR amendment.
- Follow-ups: per-department actors and more scenarios with v0.3 (recovery, concierge); "jump to night audit".

## Alternatives considered
- **A process-wide virtual clock (as `seed-demo`)** — rejected: one sandbox's speed would move every tenant's time.
- **Scenario-only timing (records on real time)** — rejected: SLAs and timeouts would never fire within a demo.
- **Dispatching commands in process with an impersonated principal** — rejected: endpoint permissions would be bypassed
  (they live on the endpoints), so the simulator could do what a user could not.
