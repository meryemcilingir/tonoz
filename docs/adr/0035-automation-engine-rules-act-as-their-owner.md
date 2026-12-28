# ADR-0035: Automation engine — typed rules that act as their owner, with static and run-time loop protection

- Status: Accepted (owner's brief of 2026-12-28 for v0.4; implementation choices marked ◆ are for review)
- Date: 2026-12-28
- Tasks: 5.1–5.5 (AU1–AU10, F-10)

## Context

v0.4 lets a hotel's managers write "when *event* and *conditions* then *actions*" rules without code
(automation-engine.md). The owner's brief for v0.4:

- Rules are "when <event> and <conditions> then <actions>", per property, edited by staff with a management permission.
- Actions run through the same commands and permission checks as people do; a rule can never do something its owner's
  role could not do.
- Loop protection: a rule cannot trigger itself or form a cycle, plus a per-rule and a per-property execution limit.
- Every execution is idempotent per triggering event, audited, and visible in the Ops Timeline.
- A test run ("dry-run") shows what a rule would do on recent events without doing it.
- A few useful templates ship with the product.

An automation is an orchestrator (modules.md §2): it owns no business logic and calls other modules' public commands.
The risk is that it becomes a way around authorization, a source of endless event loops, or a second copy of each
module's rules.

## Decision

1. **A module `Automation`** (schema `automation`, outbox and inbox). Its synchronous dependencies (modules.md §3):
   GuestServices, Housekeeping, Maintenance, Notifications (the actions — orchestrator commands), Identity (does the
   owner still hold a permission — query), FrontDesk (stay facts for enrichment fields — query) and Insights (the
   timeline history for the dry-run — query). No module depends on Automation. ◆ (Identity, FrontDesk and Insights are
   additions to the graph; all edges keep it acyclic.)

2. **The DSL is data, not code (AU1).** A rule is `{trigger, conditions, actions}` stored as `jsonb`:
   - `trigger` — one event type from the **trigger catalog** in code. Each trigger declares its typed fields
     (`string`, `number`, `boolean`, `enum` with its values): payload fields, read from the event's JSON, and a few
     **enrichment** fields resolved through query contracts (e.g. `stay.night`, `stay.requestsInCategory24h`). Each field
     says whether the Ops Timeline keeps it (only those can be used in a dry-run).
   - `conditions` — `all`/`any` groups, at most two levels deep, at most 10 comparisons ◆. Operators by type:
     `eq, neq, in` for every type; `gt, gte, lt, lte, between` for numbers; `contains` for strings; `isTrue` for booleans.
   - `actions` — 1 to 5 ◆ from the **action catalog**: `notify`, `create-service-request`, `create-hk-task`,
     `create-work-order`, `set-request-priority`. Each action declares its parameters, the subject it needs from the
     event (a room, a request) and the **permission a person needs to do the same thing**. Not built in v0.4 ◆:
     `add-guest-tag` (Guests is not a dependency; no tags exist yet) and `post-handover-note` (a handover is a shift's
     document, prepared by a person and approved by another, ADR-0031 — an automation tells colleagues with `notify`).
   - The evaluator is a pure function of the conditions and the field values; the validator rejects unknown triggers,
     fields, operators, value types, depth and size before anything is stored.

3. **Rules belong to a property and to an owner.** `automations.manage` (OW, GM) creates, edits, enables, disables and
   deletes rules; `automations.dry-run` runs a test. The **owner** is the user who last saved the rule (creating,
   editing or enabling a template counts as saving). Every save creates a new **version** (AU4); executions record the
   version they ran. Rules and versions are audited entities (security-and-authorization.md §7). Deleting a rule
   disables it and keeps its history. ◆

4. **A rule acts as its owner, never above them.**
   - **AU6, at save:** the saver must hold the permission of every action (from the request's own permission set).
   - **AU9, at execution (new):** before each action the engine asks Identity whether the owner *still* holds that
     permission in the property; if not, the action is not run and is recorded as `Denied`. A demoted or deactivated
     owner's rules therefore stop acting at once; another manager re-saves them to take them over.
   - The action itself is the module's own command through its orchestrator contract, with its own validation, limits,
     routing and idempotency — the same code the staff endpoint runs, never a shortcut into another module's tables.
   - Action → permission ◆: `create-service-request` → `requests.create`; `set-request-priority` → `requests.manage`;
     `create-hk-task` → `hk.tasks.assign`; `create-work-order` → `workorders.create`; `notify` → `handover.write`
     (telling colleagues something is what a person does on the shift handover). `notify` reaches a group defined by a
     permission: front office (`stays.check-in`), housekeeping supervisors (`hk.tasks.assign`), maintenance supervisors
     (`workorders.assign`), food and beverage (`menu.manage`), management (`automations.manage`).

5. **Loop protection in three layers.**
   - **AU8, at save (new):** each action declares the events it can cause, directly or through a known downstream chain
     (a service request is routed and becomes a cleaning task or a work order, and may later breach its SLA and
     escalate), with the fields known on them (a task the automation creates is a `TouchUp`). An edge from rule A to rule
     B exists when A can cause B's trigger and B's conditions can still hold for those known values (three-valued
     reading: unknown fields may hold anything). A rule whose actions can cause its own
     trigger is refused (`automation.rule_triggers_itself`); a rule that would close a cycle with the property's other
     enabled rules is refused (`automation.rule_cycle`, naming the other rules).
   - **AU2, at run time:** every event an action causes carries the actor `Automation` and the execution id in its
     envelope (a new scoped `AutomationActor` read by the outbox publisher). An execution triggered by such an event
     inherits the chain: `depth = parent depth + 1` and the parent's rule ids. A rule already in its chain is not run
     (a cycle the static check could not see), and nothing runs at depth > 3. Both are recorded (`SkippedLoop`,
     `SkippedDepth`) and published as `automation.loop-prevented`.
   - **AU3 / AU7 (new):** a rule runs at most 30 times per hour, a property's rules at most 200 times per hour ◆
     (property settings); excess is recorded as `SkippedRateLimit`. The count and the insert are serialised per
     property by a transaction-scoped advisory lock, so parallel events cannot overshoot.

6. **Idempotent per triggering event.** The execution row has a unique key `(tenant, rule, trigger event)`. The engine
   works in resumable steps, each its own unit of work: (1) record the execution `Running` (or find it); (2) run each
   action in a fresh scope under the idempotency key `automation:{executionId}:{index}` (messaging-and-consistency.md
   §6); (3) record the results and publish `automation.rule-executed` once. A duplicate delivery or a retry after a
   crash finds the execution and either does nothing (finished) or replays the actions, which the modules answer from
   their stored results.

7. **Failure isolation (AU10, new).** A condition that cannot be evaluated (an enrichment query failed, a stored rule
   no longer matches the catalog) records the execution as `ConditionFailed` and does not stop the other rules of the
   same event; the event is not retried for it. A failed action is recorded and the remaining actions run unless the
   action is marked `stopOnFailure`.

8. **Visible.** `automation.rule-executed` and `automation.loop-prevented` are Ops Timeline events; the events the
   actions cause show "Automation" as their actor; tasks, requests and notifications link to the execution record
   (task 5.5).

9. **Dry-run (AU5)** evaluates the conditions on the Ops Timeline's stored payloads of the last 30 days (the allow-list
   of task 2.6 — no guest ids, no staff free text) and never runs an action. Enrichment fields use their current
   values (documented limitation, shown on screen); fields the timeline does not keep cannot be used in a dry-run.

10. **Templates** are code (key, name, trigger, conditions, actions), offered in the builder and saved as ordinary
    rules (one click, editable): VIP check-in → amenity request; SLA breach → notify the supervisor; long stay, night 3
    → linen change task; second request of the same category within 24 h → priority High and notify; room out of order
    → notify the front office; low stock → notify F&B. ◆

## Consequences

- Authorization stays in one place (the modules' commands) and is checked twice for automations (at save and at each
  action); revoking a role stops its rules without anyone editing them.
- The catalog is the only place that knows event shapes; a new automatable event is a catalog entry plus a test.
- The static check refuses some harmless combinations (it assumes a request may become any department's task) —
  conservative on purpose; the run-time chain catches what it cannot see.
- New rules AU7–AU10 in business-rules.md; events `automation.rule-executed` and `automation.loop-prevented`;
  permission matrix unchanged (`automations.manage`, `automations.dry-run` exist).

## Alternatives considered

- **A system principal holding every action's permission** (automation-engine.md §3 before this ADR): simpler, but a
  rule would keep acting after its author lost the permission. Rejected in favour of AU9.
- **Expressions or scripts in conditions:** rejected (AU1) — untestable and a security surface.
- **Depth limit only:** stops loops eventually but lets A→B→A run twice; the chain check stops it at the first repeat.
- **Running the actions inside the consumer's transaction:** one transaction across modules would break the
  orchestrator rule (modules.md §2) and hold locks while other modules work.
