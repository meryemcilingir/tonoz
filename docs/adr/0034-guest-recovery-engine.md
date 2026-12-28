# ADR-0034: Guest Recovery Engine — signals from own data, one open case, credits as money operations

- Status: Accepted (owner decisions of 2026-12-27; implementation choices marked ◆ are for review)
- Date: 2026-12-27
- Task: 4.7 (S4, S5, F-8)

## Context

v0.3 adds a recovery engine: stays whose experience is going wrong (repeated or escalated requests, SLA breaches,
unhappy words) should reach the general manager before check-out. The owner decided: default unresolved window 2 hours;
a risk score from SLA breaches, escalations, repeated requests and negative keywords, weights and threshold configurable
per property with sensible defaults; compensation as a folio credit is a money operation — sensitive permission, the B6
limit applies, above the limit the GM approves.

## Decision

1. **Recovery lives in GuestServices.** Every signal comes from GuestServices' own tables (requests, escalations,
   reopens, the guest's text); no new synchronous dependency and no new module. ◆
2. **A scan, not event consumers.** A property job (every minute) looks at the stays' requests of the last 48 hours and
   inserts each signal once — unique key `(tenant, "{request}:{kind}[:{level}]")`, `ON CONFLICT DO NOTHING` — so it may
   run any number of times and concurrently. Signals: `SlaBreach`, `Escalation` (each level), `Repeat` (same category
   within 24 h), `Unresolved` (open past the window), `Reopen`, `NegativeWords` (a fixed word list in EN/TR/DE/RU/AR,
   guest channels only). ◆
3. **Score = sum of the weights of the stay's signals of the last 24 hours**, each signal keeping the weight it had when
   found. Defaults ◆: SLA breach 30, escalation 20, repeat 30, unresolved 20, reopen 25, unhappy words 25; threshold 60.
   A single breach does not open a case; a breach with a repeat does.
4. **S5: exactly one open case per stay** — a partial unique index `(tenant_id, stay_id) WHERE status = 'Open'`, insert
   with `ON CONFLICT DO NOTHING`; new signals raise its score (never lower it). A resolved case stays resolved; new risk
   later opens a new case.
5. **Workflow.** `recovery.cases.manage` (GM, FDM): list, open, notes and gestures, resolve (with the row version).
   `recovery.compensate` (GM, FDM; sensitive): a folio credit in the property currency. Within the property's
   `ReversalLimit` (B6) it is granted at once; above it, it waits for `recovery.compensation.approve` (GM; sensitive) —
   a GM's own credit above the limit counts as approved (owner, 2026-12-28: accepted), but each one writes a security event
   (`recovery.credit_self_approved_above_limit`, outcome `above_limit` or `above_owner_alert`), and above the property's
   **owner alert amount** (default 500 in the property currency ◆, a recovery setting) the owner is notified
   (`guestservices.recovery-credit-owner-alert`). Settings: `sla.policies.manage`.
6. **Billing posts it** from `guestservices.recovery-compensation-granted`: a new entry type **`Allowance`** (lowers the
   balance like a payment but is no money received) on the open folio, once per action (B3) under the folio's row lock;
   after check-out a late credit (B7). ◆
7. Notifications: case opened → `recovery.cases.manage` holders (warning); credit above the limit → approvers. The Ops
   Timeline shows cases opened and resolved.

## Consequences

- No AI is involved: the word list is deterministic and works without consent; no guest text leaves the system.
- The score is explainable on screen (each signal, its request category, time and weight).
- Notes are staff text; signals carry ids only. Erasure of a guest leaves cases with ids (no personal data). ◆
- Alternatives rejected: consumers on each GuestServices event (more moving parts, same data); a separate Recovery
  module (would need GuestServices data through contracts for every signal).
