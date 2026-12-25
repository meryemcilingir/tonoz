# 0028. Late charges: a charge that reaches Billing after check-out goes to the stay's late charges account

- Status: Accepted
- Date: 2026-12-26

## Context
Task 3.5 connects room service to Billing: Dining publishes `dining.order-delivered`, Billing posts the charge (D3).
Check-out does not wait for open orders (ADR-0027 §5), and the folio closes inside the atomic check-out (ADR-0016,
ADR-0020). So a delivery confirmed in the seconds around the check-out can reach Billing when the folio is already
closed. Until 3.4 the consumer then failed and, after its retries, ended in the platform's failed events list — a money
event that only an operator could see, and nobody at the hotel would follow up.

## Decision (owner, 2026-12-26, task brief; implementation choices marked ◆ are Claude's, listed for review)
1. **Never the failed list.** A charge for a stay whose folio is closed is recorded in the stay's **late charges**
   (`billing.late_charges`), linked to the stay and the closed folio. The closed folio stays closed (F6 unchanged).
2. **Exactly once, never lost.** "Post to the folio" and "close the folio" serialise on the folio's **row lock**
   (`SELECT … FOR UPDATE`) ◆: the check-out's `CloseFolioForCheckOut` and every automatic posting (delivery, its
   cancellation) take it first and re-read the folio. A delivery that wins posts to the open folio, and the check-out then
   sees a balance above 0 and is refused (`billing.balance_not_zero`); a check-out that wins closes the folio, and the
   delivery sees it closed and goes to late charges. A source appears at most once: on the folio (B3) or as a late charge
   (unique `(tenant, kind, source type, source id)`), checked under the lock.
3. **Follow-up at the front desk.** A **Late charges** list (front desk) shows open late charges; each is **settled**
   (the guest paid — method and reference recorded, `payments.record`) or **written off** with a reason (`folio.reverse`,
   above the property's reversal limit only FDM/GM, B6) ◆ — once (unique resolution per late charge), both in the audit
   log (`[Audited]` resolution rows). Reception is notified when one is recorded (`late-charge`, holders of
   `payments.record`) ◆.
4. **Insert-only like the folio** ◆: late charges and their resolutions are two insert-only tables (the application role has
   no `UPDATE`/`DELETE`, ADR-0010); a late charge's status is derived from its resolution.
5. **The F&B manager sees them** in the new **F&B report** (read-only), next to unbilled food. Matrix note 5 ("F&B charges
   only") is applied in the list: a caller who can neither record payments nor read financial reports sees only F&B late
   charges ◆.
6. **Cancellation after delivery** (D3: "cancellation after posting creates a reversal") ◆: the F&B manager or GM cancels
   a delivered order with a reason (`orders.cancel-delivered`, new). Billing corrects it where the charge is: a reversal on
   the open folio; a late charge nobody settled is resolved as `Cancelled`; a charge already on the closed folio or a late
   charge already settled becomes a late **credit** (the hotel owes the guest a refund), settled as a refund at the desk.

## Consequences
- Positive: no money event depends on an operator reading a failed list; the race has one defined outcome per order; the
  closed folio and the audit trail stay intact.
- Negative: a second, small ledger next to the folio; reports that sum folio entries do not see late charges until they
  read `billing.late-charge-*` events too (Insights, phase 5).
- Follow-up: invoices (v0.3+) must include settled late charges; a refund is recorded, not processed (as payments are).

## Alternatives considered
- **Reopen the closed folio** for the late charge — rejected: a closed folio is final for invoicing and the guest's copy;
  reopening breaks F6 and the night audit's figures.
- **Make check-out wait for in-flight deliveries** — rejected: check-out must not depend on the kitchen (ADR-0027 §5), and a
  delivery can still arrive after any wait.
- **A second folio of kind "late" per stay** — rejected: every folio query by stay would need a kind filter, and a folio
  implies room charges, payments and a close, which late charges do not have.
- **Optimistic concurrency only (`xmin`) and a retry** — rejected as the only guard: the loser's outcome would depend on
  retry timing; the row lock gives each side a definite answer in one attempt.
