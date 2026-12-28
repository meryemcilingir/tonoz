# Business Rules and Invariants

Single source of truth for behaviour. Other docs and test names reference these IDs. Changing a rule = update here + tests in the same change.

## T — Tenancy and security
- **T1** Every tenant-scoped row has a non-null `TenantId`; every query runs under a tenant context; a missing context fails closed (never "all tenants").
- **T2** RLS is enabled and forced on every tenant-scoped table; the application DB role is not the owner and cannot bypass RLS.
- **T3** SignalR group membership is derived only from server-side claims.
- **T4** Background jobs and event consumers run with the tenant context of the triggering message; tenant-scoped work without context fails.
- **T5** Cache keys and file paths are tenant-prefixed; exports are produced per tenant and served via short-lived signed URLs.
- **T6** Demo endpoints (sandbox, role switch, simulation, diagnostics) operate only on `IsDemo` tenants and are not registered unless demo mode is enabled. Tests (task 2.9): `T6_demo_endpoints_are_not_registered_when_demo_mode_is_off`, `T6_only_demo_sandbox_tenants_can_be_deleted`; (task 2.10) `T6_the_role_switch_does_not_exist_when_demo_mode_is_off`, `T6_a_registry_entry_pointing_at_a_real_hotel_opens_nothing`.
- **T7** Only the sign-in flow (login, refresh, logout, property selection, the demo role switch — task 2.10, demo mode only — and forgot password: request and reset, task 3.8, ADR-0024) runs without a tenant context; it reads nothing but tenant-less identity tables and, after verifying the user, that user's own memberships and role assignments — read-only (ADR-0013).

## G — Guest access
- **G1** A guest access token is bound to one Stay and is valid only while the stay is `InHouse`; check-out revokes all its tokens **in the check-out transaction** (ADR-0022); reception can revoke them at any time.
- **G2** Entry paths: (a) QR shown/printed at check-in → token directly; (b) static in-room QR → current stay of that room → verification with the booker's last name → a token for that device. No in-house stay → "contact reception" page. A static room code is 128 random bits, never derived from the room or property, stored only as a hash; rotating it invalidates the old card.
- **G3** Room move keeps the stay and its tokens; static-QR path resolves the new room's stay.
- **G4** Guest tokens are rate-limited and hashed at rest (SHA-256 of 256 random bits); failed verifications are throttled per room (5 within 15 minutes lock the room's verification for the rest of the window, whatever the IP) and per IP (fixed window on the guest entry endpoints). The lock applies to the room-QR path only: the check-in QR and devices verified earlier keep working. Reception can release a room's lock for the stay in it (audited); failures before the release stop counting.

## I — Invitations and password reset (task 3.8, ADR-0024)
- **I1** Invitation and reset links are 256-bit secrets in the URL fragment, stored only as SHA-256, single use; invitations last 7 days, reset links 1 hour. A new reset link invalidates earlier unused ones; a new invitation (or resend) for the same e-mail replaces the pending one.
- **I2** An inviter grants only roles of their mapping (OW: all but PA; GM: all but PA and OW; FDM → REC; HKS → HK; MTS → TEC; FBM → KIT, SRV), never for another property, never an administrative or sensitive permission they do not hold (`PermissionClassification`) — except that the owner may grant sensitive permissions, each such invitation a security event; organisation scope only by an organisation-level owner. Checked in the handler.
- **I3** An e-mail that already has an account accepts only after signing in with it; the signed-in e-mail must be the invitation's.
- **I4** The reset request answers the same (202, no body) for known, unknown, disabled and limited e-mails; at most 3 links per account and hour, 5 requests per IP and minute. A reset ends every session and clears the lockout.
- **I5** Links never reach the database, a log or an exception text; the delivery status (Queued/Sent/Failed) is kept per hash.

## GU — Guests (task 3.7, ADR-0025)
- **GU1** The booker of every new reservation is linked to a guest profile in the booking transaction: an existing profile only when the normalised e-mail and last name both match; otherwise a new profile, flagged as a possible duplicate when only the e-mail matches.
- **GU2** Guest data is shown per department (matrix note 7, `GuestDataAudience`): front office everything; housekeeping only name, language, VIP and housekeeping preferences (pillow, room location, room-tagged allergies, housekeeping notes); F&B only food-tagged allergies, dietary needs and F&B notes. Contact data, consents and history: front office only. Enforced by the server. **Task 3.4 (owner, 2026-12-25):** the kitchen (KIT) still cannot read profiles, but sees a room-service order's food allergies in full on its ticket — a snapshot with no name (D7, ADR-0027).
- **GU3** Every allergy is tagged Food or Room.
- **GU4** Consents are opt-in and append-only: without an entry a consent is not given; the latest entry wins and keeps its source (staff or guest), who and when. "Latest" is the highest monotonic database sequence assigned on insert, never the timestamp: decisions recorded at the same instant resolve deterministically, and the consent history lists them in that order (owner, 2026-12-26). Without AiProcessing a guest's texts are never sent to an AI provider.
- **GU5** Erasure anonymises the profile, deletes preferences, consents, stay history and reservation links, and anonymises the booker snapshot of every reservation of the guest.

## R — Inventory and reservations
- **R1** For each (RoomType, Date): `Sold + Blocked ≤ PhysicalCount − OutOfOrder + OverbookingLimit`. Enforced in the reservation transaction with optimistic concurrency; conflicts retried up to 3 times, then `NoAvailability`.
- **R2** A reservation consumes inventory for each night in `[Arrival, Departure)`; the departure night is not consumed. `Departure > Arrival`.
- **R3** Nightly prices and the cancellation policy are snapshotted at booking; later rate/policy changes never alter existing reservations.
- **R4** Cancellation releases inventory for all remaining nights in the same transaction; the penalty is computed from the snapshot policy and posted only if a folio exists or recorded as due otherwise.
- **R5** Modification (dates, room type, occupancy) is an atomic release-and-reconsume; if the new request cannot be satisfied, the original reservation remains unchanged.
- **R10** Pricing a modification (owner, 2026-12-13): nights that remain on a line with the same room type and rate plan keep their snapshot price (R3); new nights are priced at the current rates; a changed room type or rate plan re-prices the whole line, and a changed rate plan also renews the line's cancellation-policy snapshot.
- **R6** Two active room assignments never overlap for the same room (DB `EXCLUDE` constraint is the final guard).
- **R7** A room can be assigned only if its type matches the line's room type, unless an upgrade/downgrade is explicitly recorded (inventory stays counted on the booked type).
- **R8** Overbooking beyond `OverbookingLimit` requires `inventory.overbook` and is audited.
- **R9** Occupancy (adults + children) must not exceed the room type's `MaxOccupancy`.

## M — Operational status and availability changes
- **M1** Setting a room OOO for a period increments `OutOfOrder` for those dates. If this violates R1 for any date, the change is still applied (reality wins) and `InventoryConflictDetected` is raised.
- **M2** Active assignments of an OOO or OOS room inside the period are flagged as conflicts for the front desk; the system never silently reassigns guests. The `reason` of `InventoryConflictDetected` tells them apart: `RoomOutOfOrder` is critical (the room is not sellable), `RoomOutOfService` is a warning (the room is sellable but cannot be checked into until returned to service, M3/M4) (owner, 2026-12-13).
- **M3** OOS does not change inventory; it blocks new assignments and check-ins for that room until returned to service.
- **M4** A room cannot be checked into while OOO or OOS.
- **M5** Returning a room to service before `To` decrements `OutOfOrder` for the remaining dates.
- **M6** A room is deactivated (taken out of the inventory) only when no guest is in it and no active room assignment holds it for the current business date or later; otherwise the request is refused with a message saying what to do first. A deactivation and a room assignment of the same room never both succeed (row lock, ADR-0021). `PUT` cannot deactivate a room. Tests: `M6_a_room_with_an_in_house_guest_cannot_be_deactivated`, `M6_a_room_assigned_to_a_future_guest_cannot_be_deactivated_until_the_booking_moves`, `M6_parallel_assignment_and_deactivation_of_one_room_never_both_succeed`.
- **M7** When a room is deactivated, its unfinished housekeeping tasks are cancelled (never deleted) with an audited reason "room deactivated" and the housekeeping lists are refreshed; its open maintenance work orders stay open (the repair may still be needed) and are marked "room inactive" (owner, 2026-12-23).

## F — Stays and front desk
- **F1** Check-in requires: reservation `Confirmed`, arrival = current business date (earlier arrival dates allowed only as "late arrival" before night audit of that date), an active assignment to a room not OOO/OOS. A room not `Clean`/`Inspected` produces a warning; overriding is audited.
- **F2** Check-in atomically creates the Stay, sets occupancy and reservation status `InHouse`; folio opening follows via events, idempotently. Guest access tokens are minted on demand at the desk (shown once as a QR, ADR-0022), not by an event consumer: a hashed token could not be shown afterwards. The staff app shows the QR right after a successful check-in; a stay has one check-in QR at a time, so showing it again revokes the previous one.
- **F3** Walk-in = create reservation + assign + check in, in one command, obeying R1, R6, M4.
- **F4** Extension consumes inventory for added nights (R1) and extends the assignment (R6); if the current room is not available, the response proposes a room move instead of failing silently.
- **F5** Room move ends the current assignment segment and starts a new one from the move date; old room → Dirty; occupancy of both rooms updated. Transactional exception (ADR-0004).
- **F6** Check-out requires folio balance = 0; closing the folio and checking out happen atomically (transactional exception). Closed folios reject new postings.
- **F7** Early check-out releases inventory for the remaining nights, in the check-out's own transaction (ADR-0020): the nights can be sold and the room assigned again the moment the check-out answers.
- **F8** The business date advances only through a completed night audit and never moves backward.
- **F9** Night audit (minimal): lock business day → mark no-shows (reservations arriving that date, not checked in) and release their inventory → emit `RoomChargeDue` for each in-house stay for that business date → snapshot daily figures → advance business date. Each step is idempotent; a failed audit can be resumed.
- **F10** No-show penalty follows the snapshot cancellation policy.

## B — Billing
- **B1** Folio entries are immutable; corrections are `Reversal` entries referencing the original. A reversal cannot exceed the original amount, and an entry can be reversed once.
- **B2** Balance = Σ charges − Σ payments − Σ reversals of charges + Σ reversals of payments; always derivable from entries.
- **B3** Each source posts at most once: unique (SourceType, SourceId). Room charge source = (StayId, BusinessDate).
- **B4** Amounts are `decimal(19,4)` with currency; v1 rejects entries whose currency ≠ property currency.
- **B5** Charge-to-room only for an open folio of an in-house stay with room charges allowed.
- **B6** Reversals above the property's `ReversalLimit` require FDM/GM permission. The same limit applies to recovery credits (task 4.7): above it the GM approves.
- **B7** A charge that reaches Billing after the stay's folio closed goes to the stay's **late charges** — never to the failed events, never reopening the folio (owner, 2026-12-26, ADR-0028). Posting and closing serialise on the folio's row lock, so each source lands exactly once: on the folio (then the check-out is refused while the balance is not 0) or as a late charge. A late charge is settled (payment recorded) or written off with a reason (B6 limit) once, both audited; insert-only like folio entries. A cancellation of something already on a closed folio, or of a settled late charge, becomes a late credit. Tests: `B7_check_out_and_delivery_at_the_same_moment_the_charge_lands_on_the_folio_or_in_late_charges_exactly_once`, `B7_a_delivery_charge_reaching_billing_after_check_out_goes_to_the_late_charges_once_never_to_the_failed_events`, `B7_a_late_charge_is_settled_or_written_off_once_audited_and_the_fb_manager_sees_it_read_only`, `B7_the_application_role_cannot_update_or_delete_late_charges_or_their_resolutions`.

## H — Housekeeping
- **H1** Check-out → room `Dirty` + one Departure task per stay (idempotent).
- **H2** Cleanliness transitions: Dirty → Cleaning → Clean → (Inspected if required). Any state → Dirty is allowed (e.g., guest re-entry, room move). **Request tasks (owner, 2026-12-25):** a towels or amenities request task only brings something and never changes the room's cleanliness (an Inspected room stays Inspected); a cleaning request started in a Clean or Inspected room makes it Dirty first, then Cleaning. Test: `H2_delivery_tasks_never_change_the_room_and_a_cleaning_request_cleans_a_clean_room_again`.
- **H3** A housekeeper can start/complete only tasks assigned to them; supervisors can reassign. Claiming an unassigned task is atomic (first wins).
- **H4** DND defers stayover cleaning (`Deferred`, not failed). DND for more than the property threshold (default 2 consecutive days) creates a welfare-check signal for the supervisor. **Task 3.3 (owner, 2026-12-25):** a task already in progress is not interrupted — the housekeeper sees DND live and may "leave and come back later" (audited deferral, room `Dirty`); DND ending resumes deferred tasks with the same housekeeper; a stayover still deferred when the business date ends expires (H6) and the new day's stayover of a DND room starts deferred. Make Up Room raises the room's priority (+15) or creates a request task when none is open.
- **H5** Priority score is deterministic from inputs: arrival today with ETA, VIP level, early check-in request, room type demand, task age. Recomputed on relevant events. Task 5.8: base by type (departure 50, touch-up 40, request 30, stayover 20) + VIP 20 + arrival today 30 + early check-in 40 + make up room 15 + room type demand 5 per not-ready arrival of the type beyond the first (≤ 15) + age 1 per 30 minutes waiting (≤ 10); ties by ETA, age, id. Computed when a list is read (always current), returned with its reasons.
- **H6** When the business date advances, the previous days' stayover tasks that never started (`Open`/`Assigned`) are closed as `Expired` and the new day's stayover is opened. A stayover already `InProgress` is kept: its room gets no new stayover for the new date and stays `Cleaning`. Departure tasks never expire (owner, 2026-12-15).

## S — Guest services, SLA and recovery
- **S1** Every request receives an SLA policy at creation; `DueAt` is computed in property local time. **Task 3.3 (owner, 2026-12-25):** the clock runs in real elapsed minutes — `DueAt` = creation + the policy's minutes as an instant, shown in the property's local time; the business date, time zone and daylight saving never move it (an early check-in is due at the wanted local time on the arrival date). Working hours that pause it: open-questions Q24.
- **S2** The SLA clock stops when the executing entity completes; reopening restarts it with a new due time and increments `ReopenCount`.
- **S3** Each escalation level fires at most once per request. Enforced by the key (tenant, request, level) of `request_escalations`; also across reopens. Level 1 at the breach → the department's supervisors; level 2 at due + the policy's level-2 minutes → front office management.
- **S4** Recovery signals: SLA breach; escalation; ≥ 2 requests of the same category for the same stay within 24 h; a request unresolved for more than N hours (default **2 hours**, per property); reopen; negative keywords in a guest's text. Each signal has a weight; weights and the threshold are configurable per property with defaults (owner, 2026-12-27; task 4.7). Defaults ◆: SLA breach 30, escalation 20 (each level), repeat 30, unresolved 20, reopen 25, unhappy words 25; threshold 60; the score is the sum over the stay's signals of the last 24 hours, each signal found once (ADR-0034). Tests: `S4_S5_a_repeat_complaint_and_an_sla_breach_open_one_case_with_its_signals_and_the_managers_are_told`, `S4_the_threshold_weights_and_unresolved_window_are_the_propertys_and_a_low_score_opens_nothing`.
- **S5** When a stay's risk score exceeds the property threshold, exactly one active RecoveryCase exists for that stay; new signals update its score. A compensation posted to the folio as a credit is a money operation: a sensitive permission, the B6 limit applies, above it the GM approves (owner, 2026-12-27). Credits become `Allowance` entries in Billing (late credit after check-out). A GM's own credit above the limit is granted without a second approval but always writes a security event; above the property's owner alert amount (default 500) the owner is notified too (owner, 2026-12-28). Tests: `S5_two_scans_at_the_same_moment_open_exactly_one_case`, `S5_B6_a_credit_within_the_limit_reaches_the_folio_above_it_waits_for_the_gm_and_the_case_is_resolved_once`.
- **S6** Requests are routed by category → department mapping (property-configurable); unknown categories go to the front desk.
- **S7** (task 3.3, owner 2026-12-25) A stay's guest app may create at most 5 requests in 15 minutes and have 10 open; counted and inserted under a lock on the stay's gate row, so concurrent requests cannot both pass. Staff requests are not limited. The guest sees a localised message (429 `guest-services.too_many_requests`, `Retry-After`).

## D — Dining
- **D1** Order placement is idempotent by `IdempotencyKey`.
- **D2** Unavailable or out-of-stock items cannot be ordered. **Stock is reserved when the order is placed** (owner, 2026-12-25, ADR-0027 — first written "on `Accepted`"): one conditional decrement per item in the order's transaction, a check constraint keeps it ≥ 0; a rejection or a cancellation before `Preparing` restores it. Tests: `D2_two_guests_ordering_the_last_portion_at_the_same_moment_only_one_succeeds_and_stock_never_goes_negative`, `D2_an_item_switched_off_while_it_is_in_a_cart_cannot_be_ordered_and_the_menu_shows_it_unavailable`.
- **D3** A charge is posted to the folio only on `Delivered`; cancellation after posting creates a reversal. Task 3.5: the F&B manager or GM cancels a delivered order with a reason (`orders.cancel-delivered`); Billing reverses the charge on the open folio, or — after check-out — cancels the open late charge or records a late credit (B7). The food counts as unbilled. Tests: `D3_cancelling_a_delivered_order_reverses_its_room_charge_once_and_the_guest_bill_shows_both_lines`, `D3_a_delivered_order_cancelled_after_check_out_becomes_a_late_credit_and_an_open_late_charge_is_cancelled_with_its_order`.
- **D4** Order status follows the state machine: Placed → Accepted/Rejected → Preparing → Ready → PickedUp → Delivered; Cancelled allowed until Preparing (staff) or until Accepted (guest). A delivered order may be cancelled only by `orders.cancel-delivered` (D3, task 3.5).
- **D5** Unit prices are snapshotted on the order line at placement; the server prices from the menu and ignores any price or total the client sends (`D5_D1_the_server_prices_from_the_menu_ignores_client_prices_and_a_replayed_order_is_placed_once`).
- **D6** An order still `Placed` after its outlet's accept timeout (default 15 minutes) is rejected automatically (`NotAccepted`), its stock returns and the guest is told in their language; idempotent (owner, 2026-12-25). Test: `Accept_timeout_an_order_nobody_accepts_is_rejected_after_the_outlets_minutes_once_and_its_stock_returns`.
- **D7** The order keeps a snapshot of the guest's food allergies (every one in full, coded or `Other`) for the kitchen ticket and the runner — never the guest's name — cleared 30 days after delivery or the order's end, and at once on the guest's erasure (owner, 2026-12-25). The guest menu always asks guests to tell staff about allergies; a dish with one of the guest's coded allergens is marked and confirmed before ordering, never blocked; no mark never means "safe". Tests: `Allergies_the_kitchen_ticket_shows_every_food_allergy_in_full_never_the_name_and_the_menu_warns_the_guest`, `Retention_the_allergy_snapshot_is_cleared_30_days_after_delivery_not_before`.
- **D8** An order carries the business date it was placed on; the folio charge is posted on delivery (D3) on the current business date with the order's date in its description (ADR-0027 §4). Check-out does not wait for open orders: they are cancelled (`GuestDeparted`), before `Preparing` with stock returned, later as an unbilled loss for the F&B manager. Tests: `Business_date_an_order_placed_before_the_night_audit_and_delivered_after_it_keeps_its_date_and_is_charged_on_the_new_day`, `Check_out_with_open_orders_cancels_them_returns_unprepared_stock_and_records_prepared_food_as_an_unbilled_loss`.

## N — Notifications and handover (task 3.9, ADR-0031)
- **N1** A shift handover is approved once, by someone holding `handover.approve` who did not prepare it; a second approval (also at the same moment) is refused with 409, the author's with 422, anyone else's with 403.
- **N2** A handover lists the open guest requests, room-service orders, late charges and work orders as they stood when it was prepared; the list never changes afterwards (items finished since are marked, not removed).

## A — AI concierge
- **A1** Tenant, property, stay, room and user identifiers come from the authenticated session, never from model output.
- **A2** Tools are a per-property allowlist; each tool maps to one public command/query and runs the same validation and authorization as the UI.
- **A3** Every tool with a side effect — room-service order, service request, privacy (DND/MUR), late check-out request, handover to reception — requires explicit UI confirmation on a card showing the server-computed details; read-only tools (knowledge base, menu, folio summary) do not. Typing "yes" never confirms. Proposals expire after 10 minutes (owner, 2026-12-27, ADR-0033; first written "tools that spend money or change bookings").
- **A4** Each tool execution uses idempotency key `concierge:{conversationId}:{toolInvocationId}`.
- **A5** Limits, configurable per property (owner, 2026-12-27, ADR-0033): per stay 50 messages per day and 20 tool calls per hour; room-service orders placed through the chat above 150 in the property currency per day go to reception for approval instead of the kitchen; a tenant's daily token cap is 200,000. Exceeding a limit returns a "contact reception" response and is logged (A7).
- **A6** PII is redacted before leaving the system; demo tenants always use the simulated provider.
- **A7** All proposals, confirmations, executions and rejections are persisted and visible to managers.
- **A8** A guest's text is sent to an AI provider — any provider, the simulated one included — only when the guest's latest AiProcessing decision is "allowed" (opt-in; owner, 2026-12-24). Otherwise staff read the original and see why (task 3.6, ADR-0030).
- **A9** Translation never blocks the guest's action: the request exists and shows its original before translation starts; a provider error or timeout leaves the original (retried, then "unavailable"). Cached translations are per tenant and property, redacted, and expire after 30 days (task 3.6, ADR-0030).
- **A10** The concierge answers only from the knowledge base, the menu and the guest's own folio (the read-only tools); without a match it says it does not know and offers a handover to reception (a Reception request with a conversation summary, front office notified) (owner, 2026-12-27, ADR-0033).
- **A11** Emergency words (fire, medical, safety) in EN, TR, DE, RU and AR bypass the AI — no provider call, with or without consent: the chat shows the property's emergency number and reception, and an urgent staff notification is sent (owner, 2026-12-27).
- **A12** Chat transcripts are kept 30 days and are part of a guest's GDPR erasure; PII is redacted before any provider call (A6) (owner, 2026-12-27).
- **A13** Without the guest's AiProcessing consent the chat shows an opt-in card (what it means, nothing pre-selected); "No thanks" keeps the "write to reception" option. No dark patterns (owner, 2026-12-27).

## AU — Automation
- **AU1** Triggers are whitelisted integration events; actions are whitelisted commands; no user-supplied code.
- **AU2** Executions carry CorrelationId and Depth; Depth > 3 is stopped and logged.
- **AU3** A rule fires at most N times per hour per property (default 30); excess is skipped and logged.
- **AU4** Executions record the rule version; editing creates a new version.
- **AU5** Dry-run evaluates conditions against stored events and never executes actions.
- **AU6** A rule can only be saved by a user holding the permissions required by all its actions.
- **AU7** A property's rules together run at most M times per hour (default 200); excess is skipped and logged (ADR-0035).
- **AU8** A rule whose actions can cause its own trigger event, or that would close a cycle with the property's other enabled rules, cannot be saved or enabled; at run time a rule already in the execution's causation chain is not run (ADR-0035).
- **AU9** A rule acts as its owner (the user who last saved it): before each action the owner's current permissions in the property are checked; an action the owner may no longer do is recorded as denied and not run (ADR-0035).
- **AU10** Each rule is executed at most once per triggering event; a condition that cannot be evaluated or a failing action is recorded and never stops the other rules of the same event (ADR-0035).

## E — Messaging and idempotency
- **E1** Integration events are written to the outbox in the same transaction as the state change.
- **E2** Consumers are idempotent via the inbox (EventId + Consumer unique).
- **E3** Messages failing after max attempts become `Failed`, visible and replayable; never dropped silently.
- **E4** Every event carries EventId, TenantId, PropertyId, CorrelationId, CausationId, OccurredAt, SchemaVersion.
- **E5** Idempotency records live 24 h; the same key with a different payload returns 422; a concurrent duplicate returns 409.
