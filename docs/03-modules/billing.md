# Billing Module

Status: In progress (tasks 1.10–1.12, 3.5 done) · Schema: `billing` · Owner docs: `modules.md` row #6 · First release: v0.1

## 1. Purpose
Source of truth for folios, append-only folio entries, recorded payments and (later) invoice requests. It does **not**
own prices (Reservations) or orders (Dining); every other module sends money to it through events, and FrontDesk closes the
folio at check-out inside the atomic stay operation (ADR-0016).

## 2. Aggregates and key entities
| Entity | Invariants |
|---|---|
| **Folio** (one per stay) | `Open`/`Closed`; currency = property currency (B4); cached balance updated in the same transaction as each entry and always derivable from the entries (B2); `xmin` — two concurrent postings: one answers 409 `billing.folio_changed`; a closed folio rejects postings (F6, 422 `billing.folio_closed`). |
| **FolioEntry** | **Insert-only** (ADR-0010): the application role has no `UPDATE`, `DELETE` or `TRUNCATE` on `billing.folio_entries` (migration grant, tested). Positive amount + currency; type `Charge`/`Payment`/`Reversal`; a reversal stores the entry it corrects and its type, so B2 is computable from the row: + charges, − payments, − reversals of charges, + reversals of payments. **B1**: a reversal corrects a charge or payment by at most its amount, once (unique partial index), reversals are final. **B3**: unique `(tenant_id, source_type, source_id)` when a source is set (room charge source = stay + business date, task 1.12). |

## 3. Features (vertical slices)
| Feature | Type | Endpoint | Permission | Rules | Release | Status |
|---|---|---|---|---|---|---|
| GetFolio / FindFolioByStay | Query | `GET /api/folios/{id}`, `GET /api/folios?stayId=` | `folio.view` | B2 | v0.1 | ☑ |
| PostCharge | Command, idempotent | `POST /api/folios/{id}/charges` `{amount, description, category}` | `folio.post-charge` | B4, F6 | v0.1 | ☑ |
| RecordPayment | Command, idempotent | `POST /api/folios/{id}/payments` `{amount, method, reference?}` | `payments.record` | B4, F6 | v0.1 | ☑ |
| ReverseEntry | Command, idempotent | `POST /api/folios/{id}/entries/{entryId}/reversal` `{amount?, reason}` | `folio.reverse` (+ `folio.reverse-above-limit` above the limit) | B1, B6 | v0.1 | ☑ |
| GetMyFolio (guest) | Query | `GET /api/guest/folio` (no-store) | `guest.folio.view-summary` | B2 | v0.2 | ☑ (3.5) |
| ListLateCharges | Query | `GET /api/late-charges?open=&stayId=` | `folio.view` (F&B only without `payments.record` or `reports.financial`, matrix note 5) | B7 | v0.2 | ☑ (3.5) |
| SettleLateCharge | Command, idempotent | `POST /api/late-charges/{id}/settlement` `{method, reference?}` | `payments.record` | B7 | v0.2 | ☑ (3.5) |
| WriteOffLateCharge | Command, idempotent | `POST /api/late-charges/{id}/write-off` `{reason}` | `folio.reverse` (+ `folio.reverse-above-limit` above the limit) | B6, B7 | v0.2 | ☑ (3.5) |

**B6** (owner decision 2026-12-13): a reversal above the property's `ReversalLimit` needs the permission
`folio.reverse-above-limit` (FDM, GM), checked in the handler (resource-based); otherwise 403 `billing.reversal_above_limit`.
The approval flow (pending reversal approved by FDM/GM) is planned for v1.0 (roadmap 6.2).

Business date of manual postings: Billing's local copy of FrontDesk's business date (`billing.business_dates`, from `business-day-started` and `business-date-advanced`), the property's local date only before FrontDesk opened a business day.

## 4. Contracts exposed (`Billing.Contracts`)
- `IBillingApi.CloseFolioForCheckOutAsync(property, stay)` (task 1.11): the Billing part of the atomic check-out (ADR-0016) — balance must be 0 (`billing.balance_not_zero`), the folio closes and `billing.folio-closed` is published; a folio that was not opened yet is opened empty and closed. Runs in FrontDesk's unit of work.
- `CloseFolioForCheckOutAsync` takes the folio's row lock first (B7, ADR-0028), like every automatic posting.
- `IGuestFolioSummaries.GetAsync(stay)` (task 4.1, ADR-0033): the guest's own bill for the concierge's read-only tool — balance, totals and the five newest lines; its own read-only unit of work (`GetStayFolio`, the same data as `GET /api/guest/folio`).
- `BillingMessageTypes` (realtime): `billing.folio-changed`, `billing.late-charges-changed`.
- Integration events (below).

Sync dependencies: `PropertySetup.Contracts` (currency, reversal limit). Consumes FrontDesk's events through `FrontDesk.Contracts`
(asynchronous — no synchronous dependency; see modules.md §2).

## 5. Events
- Published (outbox `billing.outbox_messages`): `billing.folio-opened`, `billing.charge-posted`, `billing.payment-recorded`, `billing.entry-reversed` (with `aboveLimit`), `billing.folio-closed` (check-out, 1.11), `billing.late-charge-recorded`, `billing.late-charge-resolved` (3.5).
- Consumed (inbox `billing.inbox_messages`): `frontdesk.stay-checked-in` → open the stay's folio (idempotent; one per stay); `frontdesk.room-charge-due` (task 1.12) → room charge with source `RoomCharge` / `stayId:businessDate` and the event's business date — skipped when already posted, the unique source index refuses a concurrent duplicate (B3); `frontdesk.business-day-started` and `frontdesk.business-date-advanced` → local business date for manual postings.
- Task 3.5: `dining.order-delivered` → room-service charge under the folio's row lock (closed folio: a late charge, B7); `dining.order-cancelled` with `afterCharge` → reversal on the open folio, else the open late charge is cancelled or a late credit recorded (D3). A cancellation whose charge has not arrived yet fails and is retried.

## 6. Realtime
Task 3.5: `billing.folio-changed` {folioId, stayId} to the stay group (guest hub: the guest's bill) and the property group (the stay page's folio) after every automatic posting and the close; `billing.late-charges-changed` {stayId} to the property group (late charges list, F&B report).

## 7. Data
`billing.folios` (unique `tenant_id, stay_id`), `billing.folio_entries` (insert-only grants, unique source and reversed-once
partial indexes, check constraints: amount > 0, reversal fields consistent), outbox, inbox. Migration: `dotnet ef migrations add <Name> --project src/Modules/Billing/HospitalityOS.Modules.Billing --startup-project src/Modules/Billing/HospitalityOS.Modules.Billing --output-dir Infrastructure/Migrations`.

Task 3.5 (ADR-0028): `billing.late_charges` (kind `Charge`/`Credit`, unique `(tenant_id, kind, source_type, source_id)`, amount > 0) and `billing.late_charge_resolutions` (`Settled`/`WrittenOff`/`Cancelled`, unique per late charge, `[Audited]`), both insert-only for `hos_app`, forced RLS.

## 8. Tests
`HospitalityOS.Modules.Billing.Tests` (HTTP, Testcontainers, stays checked in through FrontDesk):
- Task 3.5 (in `HospitalityOS.Modules.Dining.Tests/BillingIntegrationTests`, through the real outbox and consumers): **B7 race** — six stays, delivery and check-out at the same moment: each charge exactly once, on the folio (check-out refused, balance not 0) or as a late charge (check-out done), or not at all when the check-out's cancellation reached the order first; **B7** a delivery reaching Billing after check-out (and redelivered twice) → one late charge, the closed folio untouched, no failed or retried delivery message, reception notified; settle/write-off once (409 afterwards), REC within the limit, GM above it, FBM reads only, three audit rows; insert-only grants (42501); **D3** cancellation after delivery → one reversal, the guest bill shows the marked charge and the correction; after check-out → a late credit; an open late charge → cancelled with its order. Isolation suite: B's late charge in routes.
- F2: check-in opens exactly one folio (`billing.folio-opened`).
- **B2**: 120 charge, 50 payment, 20 charge reversal, payment reversal → 120 / 70 / 50 / 100, and the same 100 derived by SQL from the entries.
- **B1**: reversal above the original 422, once (409 second time), reversal of a reversal 422; `UPDATE` and `DELETE` on `folio_entries` as `hos_app` → 42501.
- **B3**: a second entry with the same source → unique violation in the database.
- **B4**: USD on a EUR folio → 422. **B6**: REC within the limit 200, above it 403, FDM above it 200; event `aboveLimit`.
- E5: a charge replayed with the same key is posted once. HKS cannot read folios.
- Isolation suite: B's folio and entry in routes and bodies. Deliberate break: checking `folio.reverse` instead of `folio.reverse-above-limit` fails the B6 test.

## 9. Open issues / decisions
- Invoice requests (adapter) come in v0.3+; they must include settled late charges (ADR-0028).
- A refund (a settled late credit) is recorded, not processed — like payments.
