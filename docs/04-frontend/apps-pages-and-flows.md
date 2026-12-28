# Apps, Pages and User Flows

Release in brackets. Pages are listed under the shell that owns them; access is controlled by permissions (see the matrix), not by shell alone.

## 1. Staff app (`staff`)

### Common
- Login · Forgot password [v0.2] · Accept invitation [v0.2]
- Property switcher (users with several properties) [v0.1]
- Notification center (bell + panel) [v0.1 basic, v0.2 full] — done in 3.9: `/notifications` (all notifications, unread only, older pages, mark all read; the bell links to it); live like the bell since the owner's v0.4 review (a new notification or a reconnect loads the newest page again and puts what is new on top)
- Shift handover (per department: write, read, acknowledge, open items) [v0.2] — done in 3.9 (ADR-0031): `/handovers` (open requests, orders, late charges and work orders; prepare with shift and note; recent handovers) and `/handovers/:id` (snapshot, items done since, **Approve** for `handover.approve`, not the author)
- Profile & language [v0.1]

### Front Desk shell
- **Dashboard**: today's arrivals / departures / in-house, counts, conflicts, rooms ready [v0.1]
- **Live Room Board**: floor grid with 4 status dimensions, filters, room drawer [v0.1]
- **Availability calendar**: room types × dates with availability and rate [v0.1]
- **Reservation search/list** and **reservation detail** (lines, assignments) [v0.1]; change history [later, needs a history read model]
- **New reservation** wizard: dates → room type & rate → guest → confirm [v0.1]
- **Room assignment** (suggestions ranked by what the guest can enter now) [v0.1]; drag reservation to room [later]
- **Check-in** dialog (verify guest, room readiness warning) [v0.1]; issue QR with guest access [v0.2, task 3.1: **Guest QR** and **End guest access** on the stay page; the QR dialog opens by itself after a successful check-in or walk-in, and showing it again ends the previous code]
- **Check-out** dialog (folio review, record payment, close) [v0.1]
- **Walk-in**, **extend stay**, **room move** dialogs [v0.1]
- **Stay detail** with folio (charges, payments, reversals) [v0.1]
- **Night audit** wizard with step progress and resume [v0.1]
- **Late charges** [v0.2] — done in 3.5 (`/late-charges`, `folio.view`; nav for `payments.record`): amounts that reached a stay after check-out, settle (payment recorded) or write off with a reason, live (B7, ADR-0028)
- **Guest requests** queue (all departments, SLA countdowns) [v0.2] — task 3.3: `/guest-requests` (`requests.manage`), live through the guest services group; new requests for in-house rooms; escalation badge; early check-in from the reservation page
- **Guest profile** (preferences, history) [v0.1 basic, v0.2 full]

### Housekeeping shell (mobile-first)
- **My tasks** (priority-sorted with the arrival ETA, one large button per card to take/start/complete — swipe deferred to the polish pass, owner 2026-12-15; DND indicator with GuestServices, v0.2) [v0.1]
- **Room board** (cleanliness focus) [v0.1]
- **Supervisor: assign tasks** (drag tasks to housekeepers, workload view) [v0.1]
- **Supervisor: inspections** [v0.1]
- **Report issue** (create work order with photo) [v0.1 without photo, v0.2 photo] — photo done in 3.10 (camera on phones; uploaded after the work order is created)

### Maintenance shell (mobile-first)
- **My work orders** [v0.1] · **All work orders** (supervisor) [v0.1]
- **Work order detail** (status, notes, photos [v0.2]) — photos done in 3.10 (signed URLs, "Add photo")
- **Room out-of-order management** (set OOO/OOS with period, see conflicts) [v0.1]

### Kitchen (KDS) shell
- **Kitchen display**: tickets in columns (New / Preparing / Ready), timers, allergen highlights, sound on new ticket, large-screen layout [v0.2] — done in 3.4 (`/kitchen`, `orders.prepare`; accept-by countdown, station filter, allergies always shown in full)

### Service shell
- **Runner list**: ready orders → picked up → delivered [v0.2] — done in 3.4 (`/runner`, `orders.deliver`; phone first, allergies on every card)

### F&B management
- **Menu management** (multilingual items, availability toggle) [v0.2] — done in 3.12 (`/dining/menu`, `menu.manage`: sections and dishes with price, station, EU allergens and stock item; take off / put back; new section and dish, English required and Turkish optional)
- **Stock items** (quantities, low thresholds) [v0.2] — done in 3.12 (`/dining/stock`, `stock.manage`: on hand, alert level with "Low" icon and word, count in or write off, new item; live)
- **Losses** [v0.2] — done in 3.12 (`/dining/losses`, `menu.manage`: unbilled food by business day with the day's total and reason)
- **F&B report** [v0.2] — done in 3.5 (`/dining/report`, `menu.manage`): late room-service charges (read only), unbilled food, recent deliveries with "cancel and refund" (`orders.cancel-delivered`)

### Management shell
- **Ops Timeline** (live feed, filters by module/room/severity) [v0.1 basic, v0.4 full]
- **KPI dashboard** (occupancy, ADR, RevPAR, pickup, F&B revenue, SLA) [v0.4]
- **Reports** (daily report, revenue by category, request performance) [v0.4]
- **SLA policies** [v0.2] — done in 3.12 as Settings → SLA & routing · **Recovery cases** [v0.3]
- **Automations**: list, builder, templates, dry-run, execution history [v0.4] — task 5.3: `/automations` (rules with their trigger sentence, on/off, whose permissions they act with; the six templates), `/automations/new` (`?template=` starts from a template, switched off until saved on), `/automations/:id` (the builder: name; *When* — one trigger of the catalog; *And* — conditions in an all/any group with one nested level, only the trigger's facts, the operators of each fact's type, values of that type; *Then* — up to five actions, only those the event can carry, the ones the manager may not do shown but disabled; versions), `/automations/executions` (history, `?rule=`) and `/automations/executions/:id` (one run: rule and version, what started it, each action's outcome with a link). Navigation: section *Automation* (`automations.manage`).
- **Concierge**: settings, knowledge base, logs [v0.3]
- **Price suggestions** (rule-based, with reasons) [v0.4]

### Settings shell
- Property settings, floors, room types, rooms (with QR codes), rate plans & daily rates, cancellation policies [v0.1] — **Rooms & QR cards** done in 3.12 (`/settings/rooms`, `property.setup.manage`: rooms by number, a new printable QR card per room after a warning that the old card stops working; the card is shown once)
- Staff & roles [v0.1 read-only templates, v0.2 invitations, v1.0 custom roles]
- Outlets [v0.2] · Request categories & routing [v0.2] — done in 3.12 (`/settings/requests`: `sla.view` reads, `sla.policies.manage` changes department, minutes and level 2 per category; early check-in stays with housekeeping) · Feature flags [v0.4]
- Data: CSV import (rooms, rates, guests) / export [v0.4] · Retention & GDPR tools [v1.0]

### Demo shell (demo tenants only)
- **Role switcher** (persistent bar) [v0.1]
- **Multi-panel view** with presets [v0.1]
- **Guided tour** [v0.1]
- **Tenant Isolation Playground** [v0.1]
- **Simulator controls** [v0.2] — done in 3.11/3.12 (simulator bar: scenario, 1×/10×/60×, pause, finish now, stop, last step; v0.2 roles, the Guest card and presets "Guest requests", "Room service", "Shift handover")
- Sandbox expiry banner and reset [v0.1]

## 2. Guest app (`guest`)
- **Entry**: QR token → home; static room QR → last-name verification → home; no stay → "please contact reception" [v0.2] — **done (task 3.2):** `/enter#t=…`, `/room#c=…` (the secret is read from the fragment and removed from the address bar), `/welcome` (no access on this device), `/ended` (after check-out or revocation)
- **Home**: welcome, room, stay dates, quick actions, language switch [v0.2] — **done (task 3.2):** greeting with the hotel's name, room, arrival and departure, check-out time; language switch in the header (EN, TR, DE, RU, AR in their own names; Arabic right to left); quick actions come with the features they open
- **Room service**: menu (allergens, availability), cart, order, live order tracking [v0.2] — done in 3.4 (`/room-service`; the allergy notice always shown, coded allergens marked and confirmed before ordering)
- **Requests**: quick requests (towels, pillows, cleaning, maintenance issue) + free text in own language, live status [v0.2] — task 3.3: `/requests`, live through `/hubs/guest`; the per-stay limit shows a friendly message in the guest's language
- **Privacy**: DND / Make up room toggle [v0.2] — task 3.3: the "Your room" card on the home page (the consents page of 3.7 is `/privacy`)
- **My bill**: folio summary [v0.2] — done in 3.5 (`/bill`: charges, payments and corrections with their business date, balance; live through the guest hub)
- **Concierge chat** with confirmation cards [v0.3]
- **Preferences & consents** [v0.2]
- **Hotel info** (FAQ, hours, Wi-Fi) [v0.2] — **started (task 3.2):** name, check-in and check-out times, the hotel's local time; FAQ and Wi-Fi need content the hotel enters (later)

## 3. Landing (`landing`)
**v1 (task 2.13, 2026-12-22):** one prerendered page at the site root (`/`), English, light and dark as the system prefers: hero (wordmark, value statement, "Try the live demo" — "Live demo coming soon" and disabled while `LANDING_SETTINGS.demoUrl` is not set — and "View source on GitHub"), four product blocks with real screenshots (Command Center, front desk, housekeeping on the phone, night audit), "How it's built" (six decisions, each linked to its ADR or doc), the name line and a footer (licence, author, GitHub, LinkedIn when set). No analytics, no third-party requests, no cookies or storage. The staff app's home moved to `/command-center`; every other staff path is unchanged.

**Planned (the full page):** hero with "Open live demo" · 90-second video · signature features · **Engineering Deep Dive** (architecture diagram, module map, multi-tenancy & RLS, concurrency & `EXCLUDE` constraint, outbox recovery, secure AI tool calling, automation loop protection, testing pyramid with live CI badges, ADR list) · tech stack · roadmap · about the author / contact · licence note (source-available) [v0.1, extended each release].

## 4. Key user flows (E2E-tested)

**F-1 Booking to check-in [v0.1]**
Receptionist searches availability → creates reservation (BAR, 2 nights) → assigns room 214 → on arrival day checks in → QR shown → folio opened (event) → board shows 214 Occupied.

**F-2 Check-out to clean room [v0.1]**
Receptionist opens stay → folio shows room charges posted by night audit → records card payment → checks out (atomic close) → board: 214 Vacant/Dirty → housekeeper's phone receives departure task at top priority → starts → completes → supervisor inspects → board: 214 Inspected; front desk sees "room ready".

**F-3 Out of order with conflict [v0.1]**
Technician marks 305 OOO for 3 days (AC broken) → inventory drops → reservation assigned to 305 tomorrow is flagged → FDM notification → receptionist reassigns to 307. (The matrix gives `rooms.set-ooo` to the maintenance supervisor: the E2E test blocks the room as MTS; the notification goes to everyone with `reservations.assign-room`.)

**F-4 Concurrent last room [v0.1]**
Two receptionists book the last Deluxe for the same night simultaneously → one succeeds, the other gets "No availability — just sold" with alternatives. (Also shown in the Engineering Deep Dive as a test.)

**F-5 Night audit [v0.1]**
Receptionist runs night audit → no-shows marked → room charges posted → business date advances → KPIs snapshot; re-running is a no-op.

**F-6 Room service [v0.2]**
Guest (German) orders 2 items → KDS shows ticket with allergen note → kitchen accepts → preparing → ready → runner picks up → delivered → charge appears on guest bill and front desk folio, live.

**F-7 Request with SLA and escalation [v0.2]**
Guest (Russian) writes "the AC is not cooling" → technician sees Turkish/English translation → work order created → SLA 30 min passes → escalation to MTS → completed → guest sees "resolved".
E2E (task 3.13, `f7-request-sla-escalation.spec.ts`): in a demo sandbox, whose clock the simulator runs at 60× for the SLA; the guest (the demo guest, guest app in Russian) allows AI processing first (A8) and writes "Кондиционер не работает." (the simulated provider's phrase). The translation is read by the **maintenance supervisor** in the Guest requests queue (`requests.manage`): the technician's work order carries the guest's original text — translation on work orders is not built.

**F-8 Guest recovery [v0.3]**
Second AC complaint within 24 h + SLA breach → recovery signals → risk above threshold → RecoveryCase opened → GM notified → GM logs a compensation action (complimentary dessert) → case resolved.

**F-9 AI concierge order [v0.3]**
Guest asks concierge "Can I get a club sandwich and two cokes?" → confirmation card with server-computed total → guest confirms → order executed via Dining → KDS shows it → concierge replies with ETA.

**F-10 Automation with dry-run [v0.4]**
GM enables template "repeat request → high priority + notify" → runs dry-run (12 matches last 30 days) → enables → next repeat request triggers it → task shows "created by automation …". — Playwright `f10-automation-dry-run.spec.ts` (task 5.10): in a demo sandbox the GM opens the template in the builder, tests it on the last 30 days ("nothing was carried out"), switches it on and saves; the demo guest asks for towels twice; the front office gets the rule's notification with the room; the run is in the automation history.

**F-11 Demo first visit [v0.1]**
Visitor clicks "Open live demo" → sandbox created → multi-panel preset opens → guided tour → switches roles → visits isolation playground.
