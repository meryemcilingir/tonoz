# 0027. Dining: stock reserved at placement, allergy snapshots on the order, a Guests query, outlets inside Dining

- Status: Accepted
- Date: 2026-12-25

## Context
Task 3.4 starts Dining: multilingual menus, room-service orders (D1–D5), the kitchen display (KDS), the runner flow,
simple stock with an atomic decrement and low-stock events. Five questions had more than one reasonable answer; one
needed a new synchronous dependency and one changed a business rule (D2).

## Decision (owner, 2026-12-25)
1. **Stock is reserved when the order is placed** (D2 amended). Placement decrements every stocked line with one
   conditional statement per item (`UPDATE … SET quantity_on_hand = quantity_on_hand - n WHERE quantity_on_hand >= n`)
   inside the order's transaction, and a check constraint keeps the quantity at zero or above. Two guests ordering the
   last portion at the same moment: the row lock serialises them, one succeeds, the other is told the item is sold out.
   Stock returns when an order is rejected, cancelled before `Preparing` (by the guest while `Placed`, by staff until
   `Accepted`), or **auto-rejected**: an order still `Placed` after the outlet's accept timeout (default 15 minutes) is
   rejected by a property job with a conditional update (idempotent), and the guest is told in their language.
2. **Allergies are snapshotted onto the order.** At placement Dining asks Guests (new query edge **Dining → Guests**,
   `IGuestsApi.GetFoodNeedsAsync(stayId)`) for the guest's **food-tagged** allergies (EU allergen code or `Other`, always
   with the full text) and dietary needs, and stores them on the order. The KDS ticket and the runner view show room number
   and every food allergy in full — prominently, never collapsible — and never the guest's name (the order holds none).
   Retention: a scheduled job clears the snapshot 30 days after the order was delivered or closed; a guest's erasure
   (`guests.guest-data-erased`) clears it at once. GU2 gains the note that the kitchen sees food allergies on tickets.
3. **Allergens are the 14 EU allergens** (Regulation (EU) No 1169/2011) as codes in BuildingBlocks (`EuAllergens`), plus
   `Other` for anything else (kiwi). Menu items carry codes; food allergies in Guests gain an optional code (staff pick it
   from the list; free text stays). The guest menu warns before ordering when an item's allergen matches one of the guest's
   coded food allergies (text matching an allergen's name is only a hint for old records); the order is still allowed. The
   absence of a warning is never presented as safe: the menu always says "Allergies? Please tell our staff before
   ordering."
4. **Business date**: an order carries the business date it was placed on (KDS, reports); the folio charge is posted on
   delivery (D3) on Billing's current business date, with the order's date in its description — a closed day never
   receives entries.
5. **Check-out with open orders** is not blocked: the check-out dialog warns; check-out cancels the stay's open orders —
   before `Preparing` with stock returned, later as an **unbilled loss** with reason "guest departed", visible to the F&B
   manager.
6. **Outlets live in Dining** (room service, bar…); if a second module ever needs outlets, they move with an ADR.

## Consequences
- The database guarantees that stock never goes negative; the concurrency test runs against real PostgreSQL.
- An order that nobody accepts cannot hold stock longer than the outlet's timeout.
- Kitchen staff (KIT) see allergies on tickets without reading guest profiles; the snapshot is bounded in time.
- New dependency edge Dining → Guests (query); Guests does not depend on Dining, so the graph stays acyclic.

## Alternatives considered
- Decrement on `Accepted` (D2 as first written): both guests would be told "ordered" and one would be rejected later.
- Reading allergies live when the ticket is shown: KDS would call Guests on every refresh and KIT would need profile
  access.
- Matching free-text allergies against allergen names only: misses spellings ("fıstık"), a silent miss is unsafe.
- Posting the charge on the order's business date: a closed business day would receive entries after the night audit.
- Blocking check-out while orders are open: a new synchronous FrontDesk → Dining edge inside the atomic check-out.
- Outlets in PropertySetup: more work for a single consumer.
