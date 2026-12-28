# Letting managers automate a hotel without giving the machine more power than the manager

*Draft — not published. Tonoz v0.4, ADR-0035.*

A hotel runs on small, repeated decisions: a VIP checks in, so somebody takes fruit to the room; a request is late, so the
supervisor should know; a guest asks for towels a second time, so the request jumps the queue. v0.4 lets owners and
general managers write these as rules — *when* something happens, *and* some facts hold, *then* do this — without code.

The hard part is not the form. It is making sure a rule can never become a way around the hotel's own rules.

## 1. A rule is data, not code

A rule is JSON: a trigger from a fixed catalog (15 hotel events), conditions in `all`/`any` groups at most two levels
deep, and up to five actions from a fixed list. Every field a condition may test is typed — yes/no, a number, one of a
list — and the builder offers only the operators that make sense for it. The evaluator is a pure function of the
conditions and the event's values: property-based tests check that `neq` is the negation of `eq`, that `between` is
`gte ∧ lte`, that De Morgan holds, and that a saved rule evaluates exactly like the one the manager built. There are no
expressions and no scripts — the safest code is the code a manager cannot write.

## 2. A rule acts as a person, and only as long as that person may

Each action names the permission a person needs to do the same thing on screen: creating a guest request needs
`requests.create`, a housekeeping task `hk.tasks.assign`. Saving a rule checks that the saver holds every one of them —
an owner without `requests.create` cannot hide a request-creating rule behind automation. The saver becomes the rule's
owner, and **before every single action** the engine asks Identity whether the owner *still* holds that permission in
that hotel. Take a manager's role away and their rules stop acting the same second, without anybody editing them — the
run is recorded as "not allowed".

The action itself is the module's own command — the same validation, routing, SLA and idempotency as the staff
endpoint. Automation never writes another module's tables.

## 3. Loops: refused at save, stopped at run time

Two rules that start each other are the classic automation disaster. Tonoz stops them twice:

- **At save**, each action declares the events it can cause — directly, or through known chains (a request is routed
  to housekeeping and becomes a cleaning task, and may later breach its SLA) — together with the facts known about them
  (a task an automation creates is a touch-up). A three-valued reading of the other rules' conditions decides whether an
  edge really exists: the "night 3 → linen change" rule triggers on *stayover* tasks and creates a *touch-up*, so it
  cannot start itself. A rule that would close a cycle with the hotel's enabled rules is refused, naming the others.
- **At run time**, every event an action causes carries the actor `Automation` and the execution id in its envelope —
  and consumers pass it on to what *they* publish. The next execution inherits the chain: a rule already in it is not
  run, and nothing runs deeper than three. A test enables A (task → work order) and B (work order → task) past the
  static check and shows the chain stop at the first repeat, at depth 3, with exactly one extra task and work order.

On top, every rule runs at most 30 times an hour and a hotel's rules 200 times — counted and inserted under a
transaction-scoped advisory lock, so parallel events cannot overshoot.

## 4. Exactly once per event, and resumable

Each execution is unique per rule and triggering event. The engine works in steps, each its own transaction: record
the run, run each action under the key `automation:{execution}:{index}`, record the results. A redelivered event finds
the run; a crash between the actions and the commit replays the actions, which the modules answer from their stored
results. A test deletes the inbox row and redelivers: one run, one notification per recipient.

## 5. Test before you trust

"Test on the last 30 days" evaluates a rule — saved or not — on the Ops Timeline's stored events, in a read-only
transaction: nothing can be carried out. The timeline keeps an allow-list of each event's fields (no guest ids, no staff
free text), so a dry-run only ever sees what a manager may see anyway.

## 6. Explainable afterwards

Every run is on the Ops Timeline with the rule's name; every request, task and work order a rule created says "Created
by automation “name” (v3)" and links to the run: which version, what started it, what each action did.

---

The rule of thumb behind all of it: an automation is just another member of staff — one who works very fast, never
gets tired, and therefore must never be allowed to do anything its manager could not.
