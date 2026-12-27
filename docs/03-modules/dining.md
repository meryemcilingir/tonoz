# Dining Module

Status: In progress (task 3.4 done; management screens in 3.12) · Schema: `dining` · Owner docs: `modules.md` row #11 · First release: v0.2

## 1. Purpose
Source of truth for **outlets** (room service, bar…), their multilingual **menus**, **room-service orders** (D1–D5),
**kitchen tickets** (KDS), the **runner flow** and **simple stock**. It does **not** own charges (Billing posts them on
delivery from `dining.order-delivered`), guest profiles (Guests: the order keeps a snapshot of the guest's food allergies
for the kitchen, ADR-0027) or stays (FrontDesk).

## 2. Aggregates and key entities
| Entity | Invariants |
|---|---|
| **Outlet** | Owned by Dining (ADR-0027 §6). Code unique per property; localised name (`jsonb`); `accept_timeout_minutes` 1–240 (default 15). |
| **MenuSection** / **MenuItem** | Localised name and description (`jsonb`, fallback English, frontend-architecture.md §7); price `numeric(19,4)` + currency ≥ 0; `allergens` = codes of the 14 EU allergens (`EuAllergens`, Regulation (EU) No 1169/2011); availability; optional stock item; station `Kitchen`/`Bar`. |
| **StockItem** | `quantity_on_hand ≥ 0` (**check constraint**), low threshold, `low_signalled` (one `stock-low` per crossing). |
| **Order** | D4 state machine below. Total computed by the server from the menu (D5); business date of placement (ADR-0027 §4); `allergy_snapshot` (`jsonb`: every food allergy with code and full text, dietary needs; **no name**), cleared 30 days after delivery/end or at the guest's erasure; `reservation_id` for erasure; `unbilled_loss` for food prepared for a departed guest; `xmin`. |
| **OrderLine** | Name in the guest's language, unit price and allergens **as at placement** (D5); quantity 1–20 (check constraint); the reserved stock item. |
| **KitchenTicket** | One per order and station; `New → Preparing → Ready` (`Void` when the order ends). The order is `Preparing` with its first started ticket and `Ready` when all are ready. |

```
Placed ──accept──▶ Accepted ──ticket start──▶ Preparing ──all tickets ready──▶ Ready ──pick up──▶ PickedUp ──deliver──▶ Delivered
  │  └─reject / accept timeout─▶ Rejected (stock back)
  ├─guest cancel (only Placed) ──▶ Cancelled (stock back)
  └─staff cancel (Placed/Accepted) ─▶ Cancelled (stock back)
check-out: any open state ─▶ Cancelled "GuestDeparted" (before Preparing: stock back; later: unbilled loss)
Delivered ──cancel after delivery (orders.cancel-delivered, reason)─▶ Cancelled "AfterDelivery" (unbilled loss; Billing reverses, task 3.5)
```

## 3. Features (vertical slices)
| Feature | Type | Endpoint | Permission | Rules | Release | Status |
|---|---|---|---|---|---|---|
| GetMyMenu | Query (guest) | `GET /api/guest/dining/menu?language=` | `guest.orders.create` | D2, ADR-0027 §3 | v0.2 | ☑ |
| PlaceMyOrder | Command (guest, `Idempotency-Key`) | `POST /api/guest/dining/orders` `{ outletId, lines[{menuItemId, quantity, notes}], notes, language }` | `guest.orders.create` | D1, D2, D5, B5 | v0.2 | ☑ |
| ListMyOrders / CancelMyOrder | Query / Command (guest) | `GET /api/guest/dining/orders`, `POST …/orders/{id}/cancellation` | `guest.orders.create` | D4 | v0.2 | ☑ |
| GetMenu | Query | `GET /api/dining/menu` | `orders.view` | — | v0.2 | ☑ |
| ListOrders | Query | `GET /api/dining/orders?open=&stayId=` | `orders.view` | — | v0.2 | ☑ |
| Accept / Reject / Cancel | Command | `POST /api/dining/orders/{id}/acceptance` · `rejection` · `cancellation` | `orders.prepare` | D2, D4 | v0.2 | ☑ |
| StartTicket / TicketReady | Command | `POST /api/dining/tickets/{id}/start` · `ready` | `orders.prepare` | D4 | v0.2 | ☑ |
| PickUp / Deliver | Command | `POST /api/dining/orders/{id}/pickup` · `delivery` | `orders.deliver` | D3, D4 | v0.2 | ☑ |
| CancelDeliveredOrder | Command, idempotent | `POST /api/dining/orders/{id}/delivered-cancellation` `{reason}` | `orders.cancel-delivered` (GM, FBM; a **sensitive** permission — it creates refunds, owner 2026-12-26) | D3 | v0.2 | ☑ (3.5) |
| CreateOutlet / CreateMenuSection / CreateMenuItem / SetItemAvailability | Command | `POST /api/dining/outlets`, `POST …/outlets/{id}/sections`, `POST /api/dining/menu-items`, `PUT …/menu-items/{id}/availability` | `menu.manage` | D2 | v0.2 | ☑ (API; screens 3.12) |
| ListStockItems / CreateStockItem / AdjustStock | Query / Command | `GET`/`POST /api/dining/stock-items`, `POST …/{id}/adjustments {delta}` | `stock.manage` | D2 | v0.2 | ☑ (API; screens 3.12) |
| ListLosses | Query | `GET /api/dining/losses` | `menu.manage` | ADR-0027 §5 | v0.2 | ☑ (API; screen 3.12) |
| RejectUnacceptedOrders | Property job, every minute | — | — | D6 | v0.2 | ☑ |
| ClearOldAllergySnapshots | Property job, every hour | — | — | D7 | v0.2 | ☑ |

Permissions (owner, 2026-12-25, matrix note 8): the kitchen's steps need `orders.prepare` (FBM, KIT), the delivery steps
`orders.deliver` (FBM, KIT, SRV); the GM holds neither (execution permissions, like `hk.tasks.execute`).

## 4. Contracts exposed (`Dining.Contracts`)
- Integration events (below), realtime message types `dining.orders-changed`, `dining.menu-changed`.
- `IDiningGuestOrders` for the Concierge (task 4.1, ADR-0033): `GetMenuAsync(stay, language)` and `QuoteAsync(stay, lines, language)` (queries: server prices, one outlet — `dining.mixed_outlets` otherwise —, room, the guest's coded allergens as warnings) and `PlaceAsync(stay, lines, notes, language)` — the orchestrator command after the guest's confirmation: D1 under the concierge's idempotency key, then the guest app's placement (`OrderPlacement`, shared) on the channel `Concierge`. Each call is its own unit of work.

Sync dependencies (modules.md §3): FrontDesk (in-house stay, business date), PropertySetup (currency, rooms, time zone),
**Guests** (`IGuestsApi.GetFoodNeedsAsync(reservationId)` — food-tagged allergies and dietary needs, ADR-0027).

## 5. Events
- Published (outbox `dining.outbox_messages`): `dining.order-placed`, `dining.order-status-changed`, `dining.order-delivered`, `dining.order-cancelled`, `dining.stock-low`.
- Consumed (inbox): `frontdesk.stay-checked-out` → cancel the stay's open orders (`GuestDeparted`); `guests.guest-data-erased` → clear the allergy snapshot of the guest's reservations.
- Billing consumes `dining.order-delivered` (charge, category `FoodAndBeverage`, source `DiningOrder`/order id, B3; after check-out a late charge, B7) and `dining.order-cancelled` with `afterCharge` (reversal or late credit, D3, task 3.5); Notifications `dining.stock-low` (`stock.manage`) and `dining.order-cancelled` with an unbilled loss (`menu.manage`).

## 6. Realtime
`dining.orders-changed` to the **dining** department group (holders of `orders.view`) and to the order's stay group (guest
hub); `dining.menu-changed` to the property group when availability or stock changes.

## 7. Data
`dining.outlets`, `menu_sections`, `menu_items` (`text[]` allergens, `jsonb` texts), `stock_items` (check `quantity_on_hand >= 0`),
`orders` (indexes: property/status/placed, stay, reservation), `order_lines`, `kitchen_tickets`, outbox, inbox. Forced RLS on
all tables; `hos_platform` reads only (`tenant_id`, `property_id`) of `orders` for the property jobs. Stock reservation:
`UPDATE … SET quantity_on_hand = quantity_on_hand - n WHERE id = … AND quantity_on_hand >= n`, items in id order (no deadlock).

## 8. Tests
`HospitalityOS.Modules.Dining.Tests` (Testcontainers):
- **D2** three guests order the last portion at once → one succeeds, the others `dining.sold_out`, stock 0, the database refuses −1 (23514).
- **D5/D1** client prices and totals in the body are ignored; a replayed key places one order and reserves once.
- Break: another stay's/room's ids in the body (the order is still the guest's own), another tenant's outlet/item, an old token after check-out (401).
- **D4** Delivered/PickedUp from Placed refused; SRV cannot accept, reject or mark ready (403); KIT may deliver; guest cancel only while Placed; staff cancel only until Preparing.
- **D2** an item switched off while in the cart → `dining.item_unavailable`, nothing reserved; only `menu.manage` switches items.
- Business date: placed before the night audit, delivered after → the order keeps day D, the folio charge is on D+1 with "Room service D".
- **D6** accept timeout with a fixed clock: still Placed at 14 min, Rejected `NotAccepted` after 15, once; stock back; guest cancel returns stock.
- Allergies: the ticket (KIT and SRV views) shows every food allergy in full (coded and `Other`), the room, no name; KIT still 403 on the profile; the menu warns about coded allergens; erasure clears the snapshot.
- **D7** retention with a fixed clock: kept at 29 days, cleared after 30.
- **D3** charge on delivery only, once; `stock-low` once per crossing, the F&B manager notified.
- Check-out with an accepted and a preparing order → both cancelled, unprepared stock back, the prepared one listed as a loss, nothing charged.
- Isolation suite: B's outlet, section, item, stock item, order and ticket in routes and bodies.

## 9. Open issues / decisions
- ~~A delivery whose charge reaches Billing after the folio closed fails the consumer~~ — resolved in task 3.5 (B7, ADR-0028): it goes to the stay's late charges; the F&B report shows them.
- Management screens (menu, stock, losses), demo presets and the Ops Timeline texts for orders: task 3.12.
- Concierge orders (`IDiningApi.PlaceOrder`, channel `Concierge`): phase 4.
