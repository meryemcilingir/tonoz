# Automation Engine

Rules: AU1–AU10. Release: v0.4. Decisions: ADR-0035 (supersedes the system principal of §3: a rule acts as its owner).

## 1. Concept

Managers create **trigger → conditions → actions** rules without code. Rules are stored as a typed JSON DSL; the UI is a form-based builder (a visual drag-and-drop editor is a non-goal for 1.0).

## 2. DSL

```json
{
  "name": "Repeat AC complaint → notify maintenance supervisor",
  "trigger": { "event": "guestservices.service-request-created" },
  "conditions": {
    "all": [
      { "field": "category", "op": "eq", "value": "AirConditioning" },
      { "field": "stay.requestCountInCategory24h", "op": "gte", "value": 2 }
    ]
  },
  "actions": [
    { "type": "notify", "params": { "role": "MTS", "template": "repeat-ac-issue" } },
    { "type": "set-request-priority", "params": { "priority": "High" } }
  ]
}
```

- **Triggers**: whitelisted integration events (catalog marks them `automatable`).
- **Fields**: each trigger declares a typed field schema (payload fields + a few computed "enrichment" fields resolved via contracts, e.g. `stay.vipLevel`). The builder only offers valid fields and operators for each type.
- **Operators**: `eq, neq, in, gt, gte, lt, lte, contains, between, isTrue`; groups `all`/`any` (max depth 2).
- **Actions** (whitelisted commands): `notify`, `create-service-request`, `create-hk-task`, `create-work-order`, `set-request-priority`. Each maps to one public contract command. `add-guest-tag` and `post-handover-note` are not built in v0.4 (ADR-0035 §2). The catalogs, fields and parameters: `docs/03-modules/automation.md`.
- No scripting, no expressions beyond the above (AU1).

## 3. Execution

```
Integration event → AutomationConsumer (inbox)
  → load enabled rules for (tenant, property, trigger)        [cached, invalidated on change]
  → for each rule: evaluate conditions (pure function)
  → guard: Depth ≤ 3 (AU2), rate limit per rule (AU3)
  → execute actions sequentially, each via contract with idempotency key automation:{executionId}:{i}
  → save AutomationExecution (rule version, trigger event id, correlation, results)
```

- Actions run **as the rule's owner** (the user who last saved it, ADR-0035 §4): the owner must hold the permissions of all actions at save time (AU6) and still hold each one when it runs (AU9) — no privilege escalation via automation.
- Events produced by actions carry the same `CorrelationId` and a `CausationId` chain → `Depth`.
- Failure of one action is recorded; remaining actions continue unless the action is marked `stopOnFailure`.

## 4. Dry-run (AU5)

"What would this rule have done in the last 30 days?"
- Source: Ops Timeline projection (`insights.timeline_entries`), which stores event payloads for 90 days.
- Evaluates conditions only; never executes actions.
- Output: match count, matches per day chart, 10 sample matches with links, estimated actions.
- Enrichment fields use their **current** values (documented limitation, shown in UI).

## 5. Templates

Shipped templates (one click to enable, editable):
1. Check-out → room Dirty + departure task (built-in behaviour shown as a template for transparency; cannot be disabled).
2. VIP arrival today → notify GM and HKS at 08:00.
3. Second request of same category within 24 h → priority High + notify supervisor.
4. SLA breach → post handover note.
5. Room set OOO with future assignments → notify FDM.
6. Low stock item → notify F&B manager.

## 6. Explainability

Every task/notification/request created by automation shows "Created by automation *<rule name>* (v3) because *<event summary>*" with a link to the execution record.

Task 5.5: requests, cleaning tasks and work orders store their `AutomationOrigin` (execution id; the rule's name and version when the rule's own action created them — a task or work order routed from such a request keeps the execution only) and return it as `automation`; the screens show "Created by automation “name” (v3)", a link to the run for `automations.manage`, a label for everybody else. Notifications of kind `automation` link to the run.
