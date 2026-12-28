# Automation Module

Status: In progress (v0.4) · Schema: `automation` · Owner docs: `modules.md` row #13 · Decisions: ADR-0035 · Rules: AU1–AU10

## 1. Purpose
Managers' "when *event* and *conditions* then *actions*" rules, per property (automation-engine.md). Automation is an
**orchestrator** (modules.md §2): it owns rules, versions and executions, never business state — every action is another
module's own command. A rule acts as its owner and never above them (AU6, AU9).

## 2. The DSL (task 5.1)
A rule is `{trigger, conditions, actions}`; the code lives in `Dsl/` and `Catalog/`.

**Triggers** (`TriggerCatalog`, the whitelist of AU1) — each with typed fields. *Payload* fields come from the event's
JSON, *derived* fields are computed from it (both available in a dry-run when the Ops Timeline keeps the source fields),
*enrichment* fields are resolved through query contracts when the rule runs (a dry-run uses their current value):

| Trigger | Fields | Subjects |
|---|---|---|
| `frontdesk.stay-checked-in` | `vip`, `isWalkIn` (boolean), `nights` (derived) | room, stay |
| `frontdesk.stay-checked-out` | `early` | room, stay |
| `frontdesk.stay-extended` | `nightsAdded` (derived) | room, stay |
| `reservations.reservation-created` | `vip`, `source` (Direct/Phone/WalkIn/Ota), `nights` (derived) | — |
| `reservations.inventory-conflict-detected` | `reason` | room |
| `housekeeping.cleaning-task-created` | `type`, `priority`, `fromRequest` (derived), `stay.night` (enrichment) | room, request |
| `maintenance.work-order-created` | `category`, `priority`, `fromRequest` (derived) | room, request |
| `maintenance.room-operational-status-changed` | `state`, `openEnded` (derived) | room |
| `guestservices.service-request-created` | `category`, `channel`, `stay.requestsInCategory24h` (enrichment) | room, stay, request |
| `guestservices.sla-breached` | `category`, `minutesLate` | request |
| `guestservices.request-escalated` | `level`, `department`, `category` | room, request |
| `guestservices.room-privacy-changed` | `state` | room, stay |
| `guestservices.recovery-case-opened` | `riskScore` | room, stay |
| `dining.stock-low` | `quantity`, `threshold` | — |
| `dining.order-cancelled` | `unbilledLoss`, `afterCharge` | stay |

**Conditions**: `all`/`any` groups, at most two levels, at most 10 comparisons. Operators: `eq, neq, in` (every type),
`gt, gte, lt, lte, between` (numbers), `contains` (strings, case-insensitive), `isTrue` (booleans, no value). A missing
value makes every comparison false except `neq`. `ConditionEvaluator` is pure; a value of the wrong type throws
`ConditionEvaluationException` (AU10: recorded as `ConditionFailed`, never retried).

**Actions** (`ActionCatalog`): parameter schema, the subject they need, the permission a person needs (ADR-0035 §4) and
the events they can cause (AU8):

| Action | Parameters | Needs | Permission | Can cause |
|---|---|---|---|---|
| `notify` | `audience` (FrontOffice, Housekeeping, Maintenance, FoodAndBeverage, Management), `message` (≤ 200) | — | `handover.write` | — |
| `create-service-request` | `category` (Towels, Amenities, Cleaning, MaintenanceIssue, Other), `note`? | room | `requests.create` | request created (channel Automation), SLA breach, escalation; the routed task (`Request`) or work order |
| `create-hk-task` | `note` | room | `hk.tasks.assign` | cleaning task (`TouchUp`) |
| `create-work-order` | `category`, `priority`, `note` | room | `workorders.create` | work order (with its category and priority) |
| `set-request-priority` | `priority` (High, Urgent) | request | `requests.manage` | — |

`RuleReader` validates and normalises a rule; every problem is a field error with its path (`conditions.all[0].op`),
code `automation.invalid_rule`. `LoopAnalysis` is the static part of AU8 (three-valued: known fields of a caused event can
rule a rule's conditions out). **Templates** (`RuleTemplates`): VIP check-in → amenities request; housekeeping request
late → notify the supervisor; stayover on night 3 → linen change task; second request of a kind in 24 h → priority High
and notify the front office; room out of order → notify the front office; low stock → notify F&B.

## 3. Features
| Feature | Type | Endpoint | Permission | Rules | Release | Status |
|---|---|---|---|---|---|---|
| DSL, catalogs, evaluator, validator, templates | Library | — | — | AU1, AU8 | v0.4 | ☑ (5.1) |

## 4. Contracts exposed (`Automation.Contracts`)
Integration events only (§5). No synchronous API: no module depends on Automation.

## 5. Events
- Published (from 5.2): `automation.rule-executed`, `automation.loop-prevented` — never triggers (AU2).
- Consumed (from 5.2): the triggers of §2.

## 6. Realtime
— (from 5.2)

## 7. Data
— (from 5.2)

## 8. Tests
`HospitalityOS.Modules.Automation.Tests`. Task 5.1 (unit): operators one by one, missing values, groups, a type mismatch
throws; property-based checks with a seeded generator (four seeds × 500 cases: purity, `neq` = ¬`eq`, `in [x]` = `eq x`,
`between` = `gte ∧ lte`, De Morgan, stored form round trip); validator paths for unknown triggers (also a real but not
automatable event and the automation's own events), fields, operators, values, extra properties, depth, size, actions,
parameters and subjects; AU8 self-trigger, known values ruling it out, requests counted as their routed task, two- and
three-rule cycles; the six templates are valid, none triggers itself and together they form no cycle.

## 9. Open issues / decisions
ADR-0035 (◆ marks the choices for review).
