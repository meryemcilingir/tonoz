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
| GetCatalog | Query | `GET /api/automations/catalog` → triggers (fields with type, source, `inTimeline`, values; subjects), actions (parameters, needs, `permitted` for the caller), templates, operators per type, limits | `automations.manage` | AU1, AU6 | v0.4 | ☑ (5.2) |
| ListRules / GetRule | Query | `GET /api/automations/rules` · `/{id}` (with its versions, newest first) — the owner's name, `ownedByMe` | `automations.manage` | AU4 | v0.4 | ☑ (5.2) |
| SaveRule | Command | `POST /api/automations/rules` · `PUT /{id}` `{name, trigger, conditions, actions, isEnabled, rowVersion}` — validated (`automation.invalid_rule`), AU6 (`automation.action_not_permitted`, per action), AU8 (`automation.rule_triggers_itself`; `automation.rule_cycle` with the other rules' names, only when enabled); the saver becomes the owner; a new version | `automations.manage` | AU1, AU4, AU6, AU8 | v0.4 | ☑ (5.2) |
| SetRuleEnabled | Command | `PUT /api/automations/rules/{id}/enabled` `{isEnabled, rowVersion}` — switching on re-checks AU6/AU8 for the one who does it | `automations.manage` | AU6, AU8 | v0.4 | ☑ (5.2) |
| DeleteRule | Command | `DELETE /api/automations/rules/{id}` — stops it, keeps versions and executions | `automations.manage` | AU4 | v0.4 | ☑ (5.2) |
| CreateRuleFromTemplate | Command | `POST /api/automations/templates/{key}/rules` `{name?, isEnabled}` — the same checks as SaveRule | `automations.manage` | AU6, AU8 | v0.4 | ☑ (5.2) |
| ListExecutions / GetExecution | Query | `GET /api/automations/executions?ruleId=&page=` (50 a page, newest first) · `/{id}` — status, code, depth, room, each action's outcome and what it created | `automations.manage` | AU4, AU10 | v0.4 | ☑ (5.2) |
| Screens (task 5.3) | UI | `/automations`, `/automations/new?template=`, `/automations/:id`, `/automations/executions`, `/automations/executions/:id` (apps-pages-and-flows.md) | `automations.manage` | AU1, AU6, AU8 | v0.4 | ☑ (5.3) |
| DryRun | Query | `POST /api/automations/dry-run` `{trigger, conditions, actions?}` → `{days: 30, considered, matches, estimatedActions, usesCurrentValues, conditionErrors, truncated, perDay[{date, matches}], samples[≤10 {eventId, occurredAt, roomNumber, summaryKey, summaryArgs}]}` — the conditions on `IInsightsTimelineHistory` (the timeline's allow-listed payloads, at most 2000 newest events), enrichment with today's values (cached per subject), days in the property's time zone; a read-only unit of work: nothing can run | `automations.dry-run` | AU5 | v0.4 | ☑ (5.4) |
| Get/SetAutomationSettings | Query/command | `GET`/`PUT /api/automations/settings` `{ruleHourlyLimit (1–120, default 30), propertyHourlyLimit (≥ rule limit, ≤ 1000, default 200), rowVersion}` | `automations.manage` | AU3, AU7 | v0.4 | ☑ (5.2) |

### The engine (task 5.2)
`TriggerConsumer` (inbox `automation.inbox_messages`) → `AutomationEngine` for the property's enabled rules on the
trigger, oldest first. Per rule: the stored definition is read again against the catalog (a rule that no longer fits →
`ConditionFailed` `automation.rule_invalid`), the conditions are evaluated (enrichment resolved once per event and only
when used; a failed enrichment or a type mismatch → `ConditionFailed` `automation.condition_error`); no match → nothing
recorded. Then, each its own unit of work in a fresh scope (`ScopeRunner`: tenant, correlation, the event as causation):
1. `StartExecution` — under `pg_advisory_xact_lock` per property: the existing execution of (rule, event) is returned
   (a redelivery does nothing new, a resumed run continues); otherwise loop (`SkippedLoop`: the rule is in the chain),
   depth (`SkippedDepth`: > 3) and the limits (`SkippedRateLimit` with `automation.rule_limit_reached` /
   `automation.property_limit_reached`; counted: running, succeeded, partly or wholly failed executions of the last hour)
   decide; a final status publishes `automation.rule-executed` (+ `automation.loop-prevented`).
2. Each action (`ActionRunner`): AU9 — `IIdentityApi.HasPermissionAsync(owner, permission)` or `Denied`
   (`automation.owner_lacks_permission`); the subject from the event (`automation.subject_missing` without it); the
   module's command under `automation:{executionId:N}:{index}` with the `AutomationActor` set; a failure is recorded and
   the next action runs unless `stopOnFailure`.
3. `FinishExecution` — results, `Succeeded` / `PartiallyFailed` / `Failed`, `automation.rule-executed`.
Notifications link to `/automations/executions/{id}`.

## 4. Contracts exposed (`Automation.Contracts`)
Integration events only (§5). No synchronous API: no module depends on Automation.

## 5. Events
- Published: `automation.rule-executed` (every final execution), `automation.loop-prevented` (loop or depth) — never triggers (AU2).
- Consumed: the triggers of §2 (one consumer; a test keeps it equal to the catalog).
- Every event an action causes carries the actor `Automation` and the execution id (messaging-and-consistency.md).

## 6. Realtime
— (from 5.2)

## 7. Data
Schema `automation`, forced RLS on every table: `rules` (normalised DSL as `jsonb`, owner, version, `xmin`), `rule_versions`
(insert-only for `hos_app`, AU4), `executions` (unique `(tenant_id, rule_id, trigger_event_id)`, chain `uuid[]`, results
`jsonb`; indexes for the limits and the history), `settings` (limits per property); outbox and inbox.

## 8. Tests
`HospitalityOS.Modules.Automation.Tests`. Task 5.1 (unit): operators one by one, missing values, groups, a type mismatch
throws; property-based checks with a seeded generator (four seeds × 500 cases: purity, `neq` = ¬`eq`, `in [x]` = `eq x`,
`between` = `gte ∧ lte`, De Morgan, stored form round trip); validator paths for unknown triggers (also a real but not
automatable event and the automation's own events), fields, operators, values, extra properties, depth, size, actions,
parameters and subjects; AU8 self-trigger, known values ruling it out, requests counted as their routed task, two- and
three-rule cycles; the six templates are valid, none triggers itself and together they form no cycle.

Task 5.2 (integration, Testcontainers): a VIP check-in runs the rule and the request is the staff command's on the
channel `Automation`, its event's actor the execution; AU6 break (an owner without `requests.create` is refused per
action, the catalog says so, reception gets 403); AU9 break (the owner's role is removed → `Denied`, nothing sent); AU8
break at save (itself; a cycle names the other rule; enabling refused the same way); AU2 break (A and B enabled past the
check: B → A → B stopped at depth 3 as `SkippedLoop`, one extra work order and one task); depth 4 → `SkippedDepth`;
AU10 break (the same event redelivered, and again after its inbox row was deleted: one execution, two notifications);
AU3/AU7 (rule and property limits); T1 break (another tenant's rule: 404 on read/update/delete, never runs here); AU10
break (a corrupted stored condition → `ConditionFailed`, the other rule runs, the event is processed once); AU4 (versions,
stale row version 409, the execution records version 2, deleting keeps history); the six templates in one click.

## 9. Open issues / decisions
ADR-0035 (◆ marks the choices for review).
