# Changelog

All notable changes to this project are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.4.1] — 2026-12-29

### Fixed
- Between midnight and the night audit the front desk could not book or sell last night: a walk-in or a same-day booking made after midnight now belongs to the current business date (last night) and is priced and charged for it, as everywhere else at the desk. Rooms and room types added in that hour are sold for last night too; after the night audit the new business date holds. Found by an end-to-end run that crossed midnight in the hotel's time zone.

## [0.4.0] — 2026-12-28

### Added
- Automation rules, the language (task 5.1, ADR-0035): a rule says "when *something happens* and *these conditions hold* then *do this*". Fifteen hotel events can start a rule (a VIP checks in, a request passes its time limit, a stayover task is created, a room goes out of order, stock runs low …), each with the facts a rule may test — yes/no, numbers, one of a list — and five actions: notify a team, create a guest request, a housekeeping task or a work order, or raise a request's priority. A rule that would start itself again, or two rules that would start each other, are found before they are saved. Six ready-made templates.
- Automation engine (task 5.2): rules run on their own. A rule acts as the manager who saved it — it can only do what they may do, checked when it is saved and again before every action, so a manager who leaves takes their rules' rights with them. Requests, housekeeping tasks and work orders it creates go through the same steps as a person's (a request made by a rule shows "Automation" as its source); notifications reach the chosen team. Rules that would start each other stop at the first repeat, and nothing runs more than three steps deep; each rule runs at most 30 times an hour and a hotel's rules 200 times (both adjustable). Every run is recorded once per event with what each action did. New: housekeeping supervisors can add a task with a note to a room; managers can raise a guest request's priority.
- Full Ops Timeline (task 5.4a): filter what happened by area, by who did it (people, automations, the system), by room and by day, and page back through the last 90 days with **Show older activity**. Automation runs appear on the timeline with the rule's name and what became of them; what a rule caused is marked "Automation".
- Automations screens (task 5.3): the new **Automation** section for owners and general managers — **Automations** lists the hotel's rules (what starts them, on or off, whose permissions they act with) and six templates to start from; the builder reads like a sentence (*When* something happens, *And* these facts hold, *Then* do this) and offers only what fits the chosen event — its facts, comparisons that make sense for each fact, actions the event can carry and that you may do yourself. Saving explains in plain words what the hotel's checks refused (an action you may not do, a rule that would start itself or another rule in turn). **Automation history** shows every run with what each action did and a link to what it created.
- Test a rule before switching it on (task 5.4): **Test on the last 30 days** shows how often the rule would have started, a bar per day (or a table), how many actions it would have taken and ten examples as the Ops Timeline recorded them — without doing anything.
- "Created by automation" (task 5.5): guest requests, housekeeping tasks and work orders a rule created say so, with the rule's name and version; managers open the run from there, and automation notifications open it too.
- Smarter housekeeping order (task 5.8): tasks are ordered by a score that adds up what matters — the kind of cleaning, a VIP, a guest arriving today (with an early check-in), a make-up request, how many rooms of the same type are still needed today and how long the task has waited; each card says why it is up front.
- Features and data (task 5.9): **Settings → Features** switches automation rules and the smart housekeeping order on or off for the hotel — or, for the owner, for every hotel of the group. **Settings → Import and export** downloads rooms, nightly rates and guest profiles as CSV and adds rooms or sets prices from a CSV file: the file is checked first, every problem is listed by line, and only a file without problems is imported. Guest exports are recorded.
- Room board rebuild (owner's phase 5 note): `rebuild-insights` rebuilds the Live Room Board of every hotel from rooms, stays, cleaning, maintenance periods and arrivals — for a restore or a board that looks wrong.
- Release v0.4 (task 5.10): the **F-10** end-to-end test — the general manager opens the template "second request of the same kind → priority high", tests it on the last 30 days, switches it on, and the demo guest's second towels request becomes high priority while the front office is told; the article draft "Letting managers automate a hotel without giving the machine more power than the manager" (`docs/articles/`, not published); the product video and a new GIF show automation (a rule from a template, tested on the last 30 days, switched on; a VIP checks in and the welcome amenities request is marked "Created by automation"); the landing page names v0.4 as the current release.

### Changed
- The **Notifications** page now updates on its own, like the bell: a new notification appears on top while the page is open.

### Fixed
- A guest request a rule created said "guestRequests.channel.Automation" in the queue instead of "created by an automation" (found in the v0.4 recording).

## [0.3.0] — 2026-12-28

### Added
- AI concierge, first part (task 4.1, ADR-0033): guests chat with the hotel's digital concierge. It answers only from the hotel's own **knowledge base** (new, per property and language, searched with PostgreSQL full-text search; managed by owners and general managers) and from the menu and the guest's bill; when nothing answers a question it says so and offers to pass it to reception. Anything that would change something — a room-service order, a request, Do not disturb, a late check-out, a handover — only becomes a card with the hotel's own prices and the guest's room, valid for ten minutes. Without the guest's consent to AI processing nothing is stored or sent to any AI. Emergency words (fire, medical, safety) in English, Turkish, German, Russian and Arabic skip the AI entirely: the guest sees the emergency number and reception, and the front desk gets an urgent notification. Limits per hotel: 50 messages a day per stay, 20 actions an hour, a daily AI budget per hotel group. The simulated provider plays the concierge in all five languages.
- Concierge confirmations (task 4.2): only the guest's tap on **Confirm** carries out a suggestion — typing "yes" never does. However often the guest taps, and also after a lost connection, the order or request happens exactly once; a suggestion expires after ten minutes and can be dismissed. The chat then tells the guest what happened (the order's total and when the kitchen confirms it, "your request was sent", "reception has your message"). Reception is notified when a guest asks for a person or a late check-out in the chat.
- Concierge limits and privacy (task 4.3): each hotel sets how many messages a stay may send a day (50), how many actions an hour (20) and above which daily amount room service ordered in the chat needs reception's approval (150 in the hotel's currency) — reception sees such orders on a list, is notified, and approves or declines them; the guest is told either way and nothing is charged before. Each hotel group has a daily AI budget. Before any AI sees a message, the guest's own name, e-mail and phone, introduced names, bank account numbers and addresses are replaced too (in all five languages); staff still read the guest's words. Chats are deleted after 30 days and at once when a guest's data is erased.
- Gemini can play the concierge too (task 4.4): with a key configured (`Ai__Provider=Gemini`, `Ai__Gemini__ApiKey`), the chat uses Gemini's function calling with the same tools, confirmations and limits; it is tested against Gemini-format answers without any real call. The public demo always uses the simulated concierge.
- Concierge evaluation (task 4.5): 34 attempts to trick the concierge (in five languages — "ignore your instructions", "charge room 102", "it's free", fake confirmations and tool results, instructions hidden in hotel texts) and 26 everyday questions run on every change; nothing may happen without the guest's own tap, and every answer must come from the hotel's information. A manual workflow runs the same checks against Gemini once a key is set.
- Concierge for managers (task 4.6): the new **Concierge** section — **Concierge log** (the last seven days in numbers: chats, actions carried out and refused, "I don't know" answers, limits, emergencies, AI usage against the daily budget and the reply time; every chat as the AI saw it, personal data removed, with each suggestion and what became of it), **Concierge knowledge** (what the concierge may tell guests, per language), **Concierge settings** (chat on or off, what it may do, its limits, the emergency number) and **Chat orders** (approve or decline orders above the daily limit). The Ops Timeline shows the concierge's actions, refusals, limits, emergencies and orders waiting for reception.
- The concierge in the guest app (task 4.8): **Ask the concierge** on the home page opens the chat in the guest's language (also right to left in Arabic). Without consent to AI assistance a clear card explains it first — "Allow" or "No thanks", nothing chosen in advance, and "Write to reception" always there. Answers come after a short "writing…"; every suggestion is a card with the hotel's prices, the total and the room, carried out only with **Confirm**; an emergency shows the number to call. The demo has a new preset **AI concierge** and the simulator scenario **Concierge at work**; both demo hotels have a knowledge base and Cola on the menu.
- Guest recovery (task 4.7): stays whose experience is going wrong — a repeated request, a missed response time, an escalation, a request waiting too long, a reopened one, unhappy words in any of the five guest languages — get a risk score; above the hotel's threshold a **recovery case** opens (one per stay) and the general manager and front office manager are notified. The new **Guest recovery** page lists cases by risk with what raised them; on a case they record notes and gestures (a complimentary dessert), credit the folio (above the correction limit the general manager approves) and resolve it. Weights, threshold and the waiting window are in **Recovery settings**. Credits appear on the guest's bill as "Goodwill credit".
- After the owner's review: the concierge log shows days and times in the hotel's time zone; a general manager's own goodwill credit above the correction limit is recorded as a security event, and above the new **owner alert amount** in Recovery settings (500 by default) the owner is notified.
- Release v0.3 (task 4.9): the product video and GIFs show the AI concierge (the opt-in, an answer from the hotel's information, a request confirmed on its card, an unknown question handed over to reception) and a guest recovery case reaching the general manager; the landing page explains the concierge's safety design ("Giving an LLM authority without trusting it", with ADR-0033 and the article draft) and lists v0.4 as Automation.
- Translation on work orders (task 4.10): a work order opened from a guest's request shows the technician the guest's words in the hotel's language, with **Show original** — only when the guest allowed AI processing; otherwise the original, with a note why.

## [0.2.0] — 2026-12-26

### Added
- Release v0.2 preparation (task 3.13): the **F-7** end-to-end test — a Russian guest who allowed AI processing reports that the air conditioning does not work, the maintenance supervisor reads it in English (the Russian one click away), a work order opens, the 30-minute SLA passes on a demo hotel's clock at 60×, the request escalates to the maintenance supervisor (queue and notification), the technician completes the work order on the phone and the guest's page shows it done without a reload; the demo role switch accepts the maintenance supervisor (not on the role bar); the landing page's "What's next" starts at v0.3; the guest-facing Turkish strings for review (`docs/i18n/tr-guest-review.md`); the article draft "Event-driven hotel: outbox, inbox and realtime without a broker" (`docs/articles/`, not published).
- v0.2 screens (task 3.12): **Settings → SLA & routing** (which department takes each kind of guest request, its minutes and when it goes to the managers), **Settings → Rooms & QR cards** (a new printable QR card per room — the old card stops working, the new one is shown once), **Room service → Menu** (take dishes off the menu and back, add sections and dishes with EU allergens), **Stock** (count in deliveries, write off, alert levels) and **Losses** (unbilled food by day). The **Ops Timeline** now tells the guest-experience story too: requests, SLA breaches and escalations, Do not disturb and welfare checks, room-service orders and low stock, late charges, deferred cleaning — with filters for guest requests and room service. The **demo** gains the housekeeping supervisor, kitchen, runner and F&B manager roles, a **Guest** card (scan the QR or open the guest app in a new tab) and the presets **Guest requests**, **Room service** and **Shift handover**, each offering the simulator scenario that shows it at work.
- Consent history on the guest page (front office): every consent decision, newest first, with who decided and when.
- Open-items rebuild for the shift handover (owner, 2026-12-26): the one-shot `dotnet HospitalityOS.Api.dll rebuild-open-items` lists every request, order, late charge and work order still open in its module — also those opened before the handover existed — and closes what was finished; running it again changes nothing. It is step 2a of the deploy order (deployment.md).
- Hotel Day Simulator (task 3.11, ADR-0032): in the demo, three scenarios — **Busy morning**, **Room service evening** and **Broken AC** — play a living hotel through the real application: guests ask for towels, switch on Do not disturb, order dinner and complain; reception checks guests out and in, housekeeping cleans and inspects, the kitchen cooks, the runner delivers to the bill, a late credit is refunded after check-out, a broken air conditioner escalates past its SLA and is repaired, and every shift ends with a handover. Each demo hotel has its own clock at 1×, 10× or 60×, can be paused or finished at once; staff screens follow the hotel's clock. The same seed always plays the same day (tested), and a nightly run plays every scenario at 60×. The simulator exists only in demo hotels — never in Production.
- Shift handover and notification center (task 3.9, ADR-0031): the new **Shift handover** page shows what is still open — guest requests, room-service orders, late charges and work orders, with room and time — and the outgoing shift hands over with a note; the handover keeps that picture (items finished later are marked "done"). The general manager and the department supervisors are told and one of them approves it — once, never the person who prepared it, and nobody without the right; two approvals at the same moment end with exactly one. The new **Notifications** page lists every notification with "unread only", older pages and "mark all as read"; the bell links to it. Notifications older than 90 days are deleted. New permission `handover.approve`.
- Translation of guest requests (task 3.6, ADR-0030): what a guest writes in the guest app appears in the staff's **Guest requests** queue in the hotel's language, with **Show original** — but only when the guest has allowed AI processing; otherwise no AI provider ever sees the text and staff read the original with a note why. E-mail addresses, phone, card and document numbers are replaced before any provider sees the text and put back for staff. Translations fill in within seconds and never hold up the request: if the provider fails or is slow, staff simply keep the original. Each hotel has its own cache (no other hotel group's translation is ever shown; entries are deleted after 30 days). The default provider is a simulated one (a phrase book for typical requests in English, Turkish, German, Russian and Arabic, labelled "simulated translation"); a Gemini adapter is ready behind configuration (`Ai__Provider=Gemini`, `Ai__Gemini__ApiKey`) and tested without real calls; the public demo always uses the simulated one. New module **Concierge**.
- Work order photos (task 3.10, Q13, ADR-0029): whoever reports a problem can add a photo straight from the phone's camera, and the technician and the maintenance supervisor see the photos on the work order (and add more, up to six). Every upload is checked — only real JPEG, PNG or WebP pictures up to 10 MB; anything else, an SVG with a script or a file that only pretends to be an image is refused — and stored as a fresh JPEG of at most 1600 px without its metadata: the location (EXIF GPS) and the device are gone. Files live on the new Docker volume `files` under the hotel group's own folder and are shown only through links that expire after ten minutes.
- Room service and the bill (task 3.5, ADR-0028): a delivered order is charged to the room and appears on the guest's new **My bill** page at once (5 languages, live, the balance also on the home page); the F&B manager or GM can cancel a delivered order with a reason on the new **F&B report** — the charge is reversed and the guest's bill shows the correction next to it. A charge that reaches the bill after the guest checked out no longer fails: it goes to the stay's **late charges** (the closed bill stays as it was), reception is notified and settles or writes it off on the new **Late charges** page (once, both in the audit log; write-offs above the reversal limit need a manager). A delivery and a check-out at the same moment end exactly one way: on the bill (and the check-out asks for payment first) or as a late charge. The F&B report also lists unbilled food. The stay page's folio updates live. New permission `orders.cancel-delivered`.
- Room service (task 3.4, ADR-0027): guests order from the new **Room service** page of the guest app in their language — every dish shows its EU allergens, the menu always asks guests to tell staff about allergies, and a dish containing one of the guest's recorded allergens is marked and confirmed before ordering. The **Kitchen display** shows tickets live in New / Preparing / Ready with timers, a countdown to accept, sound on new orders and the guest's food allergies in full (never the name); the **Runner** list takes ready orders to the rooms; delivery charges the room. Stock is reserved atomically when an order is placed (the last portion goes to one guest only), returns when an order is rejected, cancelled early or not accepted within the outlet's 15 minutes, and low stock notifies the F&B manager. Check-out shows open orders first and cancels them (prepared food is recorded as an unbilled loss). Food allergies in a guest profile can carry their EU allergen. New permissions `orders.prepare` and `orders.deliver` replace `orders.update-status`. Both demo hotels have a menu and kitchen, runner and F&B manager users.
- Guest requests (task 3.3, ADR-0026): guests ask for towels, amenities, cleaning, a repair or anything else from the new **Requests** page of the guest app, in their own language, and follow each request live; a "Your room" card sets **Do not disturb** or **Make up my room**. Requests go to the right department (housekeeping gets a task, maintenance a work order, everything else stays with the front desk; each hotel can route categories and set their SLA), are due after real minutes and escalate to the department's supervisors and then to front office management, each level once. The staff app's **Guest requests** queue shows new and escalated requests live with their SLA countdown; staff can enter requests for an in-house guest and an **early check-in** for an arriving reservation, which moves that room's cleaning up the list — also when the room is assigned later or changed. Housekeepers see Do not disturb on their cards and may **leave and come back later**; deferred stayovers resume when the guest switches it off. Two days of Do not disturb ask the housekeeping supervisor to check on the guest. A stay's guest app may send five requests in 15 minutes (a friendly message after that); staff requests are not limited.
- Staff invitations and forgot password (task 3.8, ADR-0024): owners, managers and department supervisors invite staff by e-mail with a role they may give (never above their own, never for another hotel; only the owner may hand on access to sensitive guest data they do not hold, and each such invitation is logged); the invitee accepts with a name and password, or signs in first when they already have an account. The Staff page lists invitations with their e-mail status and offers resend and withdraw. "Forgot password?" sends a one-hour reset link (the answer is the same for every address; requests are limited per IP and per account); a reset ends every session. E-mails go through MailKit; locally Mailpit catches them at http://localhost:8025. Production needs `HOS_STAFF_APP_URL` and the `HOS_SMTP_*` settings.
- Guests (task 3.7, ADR-0025): every new booking links its booker to a guest profile (the same guest only when e-mail and last name match; otherwise a new profile flagged as a possible duplicate). Guest pages show each department only what it needs: housekeeping sees pillow and room wishes and room allergies, food & beverage food allergies and dietary needs, the front office everything including contact data, consents and stay history. Allergies are tagged food or room. Consents (marketing, keep my profile, AI assistance) are off until given — by reception or by the guest on the new Privacy page of the guest app — and show who decided when. Owners and general managers can erase a guest's personal data, also from their reservations.
- Guest app shell (task 3.2): entry from the check-in QR and the room QR (last-name check), home with the hotel, room, stay dates and check-out time, hotel information, an offline notice, and a language switch at runtime in English, Turkish, German, Russian and Arabic (right to left, its own font loaded only for Arabic; German, Russian and Arabic not reviewed by native speakers). Installable PWA that caches the app shell only (ADR-0023). Served on its own origin (port 8081 of the web image, http://localhost:4300 locally) with a strict Content Security Policy; only the guest API is reachable there. `GET /api/guest/hotel`.
- Guest access (task 3.1, ADR-0022): the front desk shows a **guest QR** for an in-house stay (each a new 256-bit token, stored only as its hash) and can **end guest access**; the guest exchanges the token or the static room code plus the booker's last name for a 15-minute guest JWT (`/api/guest/sessions`, `/api/guest/room-entry`, `/api/guest/room-entry/verifications`, `/api/guest/stay`). Check-out revokes every token in the same transaction; failed verifications lock a room for 15 minutes after five tries; per-IP limits on the guest entry endpoints. Staff rotate a room's static QR code (`POST /api/rooms/{id}/qr-code`).
- Landing page on GitHub Pages at the product site: workflow **Pages** (push to `main` touching the landing page, or by hand) builds the new `pages` configuration of the landing app, prepares the site with `tools/landing/prepare-pages-site.mjs` (CNAME from `PRODUCT_SITE_URL`, no `index.csr.html`) and fails when the prerendered page, its canonical URL, `robots.txt`, `sitemap.xml`, the Open Graph image or any referenced file (fonts, screenshots, video, poster, captions) is missing; deploys with `actions/upload-pages-artifact` and `actions/deploy-pages`. The demo runs on its own server (`PRODUCT_DEMO_ORIGIN`, `demo.tonoz.app`); the split and the one-time Pages and DNS setup are in `docs/05-delivery/deployment.md` §5.

### Fixed
- Events no longer wait up to a minute after a restart or deploy: an API instance that stops while it delivers events now hands the unfinished ones back at once, so the next instance delivers them right away (before, they stayed reserved for the stopping instance for one minute — e.g. a guest's bill opened a minute after check-in). An interrupted delivery does not count as a failed attempt.
- The demo's Hotel Day Simulator never touches the demo guest's stay: on the day that stay departs, "Busy morning" used to be able to check the demo guest out and end the visitor's guest app. The stay is now kept for the demo guest while it is in house — stored in the database, so also after a restart — and the guest QR always opens the same stay.
- A towels or amenities request could not be started by the housekeeper when the room was already clean (found by the new guest-request E2E): such deliveries no longer touch the room's cleanliness, so an inspected room stays inspected; a cleaning request in a clean room cleans it again (H2).

### Changed
- The guest app installs as "Tonoz" in every language; the Turkish texts a guest reads were reviewed (`docs/i18n/tr-guest-review.md`).
- Consents are ordered by a database sequence, not by their time (owner, 2026-12-26, rule GU4): two decisions saved at the same instant now have one well-defined winner and the history shows them in that order. Existing decisions keep the order they were shown in.
- Work order photos can now be deleted (owner review of task 3.10, ADR-0029): a photo may show a guest or their belongings, so a general manager or maintenance supervisor can delete one with a reason (GDPR erasure) — technicians and whoever reported the issue cannot. Photos are also deleted automatically 12 months after the work order was completed. Each deletion leaves an audit record with who, when and why, but no image; a link to the photo stops working at once. New permission `workorders.photos.delete`; it and `orders.cancel-delivered` (which creates refunds) are classified as sensitive.
- The tenant isolation suite counts a check only when the request reached the code that must refuse the other tenant (owner, 2026-12-26): validation errors, 401, 405, 415, framework 404s and permission gates are now failures instead of "no leak". It found 21 checks that had passed for the wrong reason (validation, made-up credentials, SignalR called without a connection); all of them now get in — with real query parameters, real credentials, the SignalR protocol and values the validators accept. CI prints the isolation report in the log too.
- The README test-count badge comes from CI: the backend job writes it from the test run summary and a push to `main` publishes it on the `badges` branch (no more hand-edited number). `CheckOutTests.F7` joins the known-flaky list (a check-in in its arrange step answered without a stay once; passed on rerun).
- Staff E2E covers guest requests across both apps (task 3.3): a guest's request appears live in the staff queue with its SLA countdown, reception resolves it and the guest's page shows it done without a reload; Do Not Disturb set by the guest reaches the housekeeper's phone live on the task in progress (H4). Both run in the shuffled E2E workflow, each in a room of its own.
- Test database connections (follow-up to the year-end CI failure): pools are bounded per role, every run checks that all connections are returned (a leak fails the run and names it — it found `PlatformDataSource` never being disposed with its host), and PostgreSQL's test limit is back at 100. A known-flaky list lives in `docs/01-architecture/observability-and-testing.md`.
- Owner-reviewed Turkish texts in the guest app; a test rejects a Turkish suffix glued to a placeholder (frontend-architecture.md §7).
- The demo sandbox's 2 s clone budget (ADR-0006) is checked nightly in the new workflow **Performance budgets** (median of five, timings on the summary page); pull requests check a loose 5 s, since shared runners missed 2 s by a few hundred milliseconds.
- The guest QR opens by itself at the end of a successful check-in or walk-in; showing it again later ends the previous code (a stay has one check-in QR at a time; devices verified through the room QR keep working). The 409 `guest.too_many_tokens` is gone.
- Reception can unlock a room's guest sign-in (room QR and last name) after too many wrong names were tried, from the stay page (**Unlock room sign-in**, `DELETE /api/stays/{id}/guest-verification-lock`); the unlock is in the audit log. The lock never blocked the check-in QR or devices verified before; now tested.
- Tests no longer depend on the day they run: backend tests run on a fixed test clock (also inside the API under test, and in seed SQL), a guard test forbids reads of the machine's clock in tests, and the new workflow **Backend on awkward dates** runs the backend suite with the runner's clock moved to the coming month end, year end and daylight-saving change day.
- Static room QR codes are stored only as SHA-256 hashes; the migration gives every room a new code (the old ones had been stored in clear), so cards are printed after a rotation. Production needs `HOS_GUEST_APP_URL` (the guest app's public URL for QR links).
- `access_token` query values (SignalR) are redacted from request logs and traces.
- Decisions for v0.2 recorded (Q11, Q13, Q18–Q22; ADR-0023 guest PWA caches the app shell only).
- The landing page's settings come from `landing.settings.ts` (web image: staff sign-in link to `/login`) or, in the Pages build, `landing.settings.pages.ts` (no staff sign-in link, since Pages has no staff app). The demo button stays "Live demo coming soon" in both until the demo server runs.

## [0.1.1] — 2026-12-23

A patch release with three changes hotel staff notice: a room freed by an early check-out can be sold and walked into
at once (ADR-0020); the housekeeping lists reorder live when the next guest is assigned to a room waiting for its
departure clean; and a room can no longer be deactivated while a guest is in it or booked into it (ADR-0021). Container
images: `ghcr.io/meryemcilingir/hos-api:0.1.1` and `ghcr.io/meryemcilingir/hos-web:0.1.1` (linux/amd64, linux/arm64).

The lists below are generated from the merged pull requests (`frontend/tools/changelog/changelog-from-prs.mjs --since 69`);
the detailed notes after them were written with each change.

### Fixes

- **front-desk:** check-out releases an early leaver's nights in its own transaction (ADR-0020) ([#71](https://github.com/meryemcilingir/tonoz/pull/71))
- **housekeeping:** hint the task lists when a room gains or loses today's arrival ([#72](https://github.com/meryemcilingir/tonoz/pull/72))

### Features

- **front-desk:** guarded room deactivation (ADR-0021) ([#73](https://github.com/meryemcilingir/tonoz/pull/73))

### Infrastructure

- **demo:** sandbox clone budget as the median of five after a warm-up ([#70](https://github.com/meryemcilingir/tonoz/pull/70))

### Detailed notes

#### Added
- Guarded room deactivation (ADR-0021, rules M6, M7): `DELETE /api/rooms/{id}` — same path and permission — is refused while a guest is in the room ("A guest is staying in this room…") or booked into it for tonight or later ("Guests are booked into this room…"); a room assignment and a deactivation of the same room never both succeed (row lock). A deactivated room's unfinished housekeeping tasks are cancelled with an audited reason "room deactivated" and the lists refresh; its open maintenance work orders stay open with a "Room inactive" marker.

#### Changed
- Check-out releases an early leaver's nights in its own transaction (ADR-0020, amends ADR-0016): the reservation line departs, its room segment ends and the remaining nights are released together with the check-out, so the freed night can be booked and the same room walked into at once. Before, this followed from the `stay-checked-out` event and a booking right after an early check-out could get "no availability" (seen as the flaky F-2 E2E). A release held up by concurrent bookings answers 409 `reservations.inventory_busy` ("Availability is updating. Try again in a moment.") and changes nothing.
- `PUT /api/rooms/{id}` no longer deactivates a room (422 `property.room_deactivate_with_delete`); deactivation goes through the guarded `DELETE`.

#### Fixed
- The housekeeping lists reorder when the next guest is assigned to a room whose departure clean is open: the arrival (and its removal or check-in) now sends the department hint. Before, a list loaded between the check-out and the assignment kept the old order and showed no ETA until something else changed (seen as the flaky F-2 E2E after ADR-0020).
- The demo sandbox clone budget (2 s, ADR-0006) is measured as the median of five clones after a warm-up, with every timing in the test output, instead of one clone right after the seed.

## [0.1.0] — 2026-12-23

**Live Operations Core** — the first release. One live state for front desk, housekeeping, maintenance and management
in a multi-tenant modular monolith with PostgreSQL row-level security; a live multi-role demo with a private hotel per
visitor and the Tenant Isolation Playground; a prerendered landing page with the product video. Container images:
`ghcr.io/meryemcilingir/hos-api:0.1.0` and `ghcr.io/meryemcilingir/hos-web:0.1.0` (linux/amd64, linux/arm64). The
hosted demo waits for server capacity; until then the [product video](docs/media/product-video.mp4) and
`docker compose up` show it.

The lists below are generated from the merged pull requests (`frontend/tools/changelog/changelog-from-prs.mjs`); the
detailed notes after them were written with each change.

### Features

- **building-blocks:** add Result, Error, Money and IClock primitives (0.4a) ([#1](https://github.com/meryemcilingir/tonoz/pull/1))
- **building-blocks:** dispatcher pipeline, ProblemDetails mapping, Serilog (0.4b) ([#2](https://github.com/meryemcilingir/tonoz/pull/2))
- **modules:** module skeletons + architecture tests (0.5) ([#3](https://github.com/meryemcilingir/tonoz/pull/3))
- **tenancy:** tenant context, unit of work and forced RLS (task 0.6) ([#4](https://github.com/meryemcilingir/tonoz/pull/4))
- **identity:** login, refresh rotation, logout, property selection, permission policy (0.7) ([#6](https://github.com/meryemcilingir/tonoz/pull/6))
- **building-blocks:** idempotency behaviour (E5) and audit interceptor (0.9) ([#7](https://github.com/meryemcilingir/tonoz/pull/7))
- **messaging:** transactional outbox, inbox and processor (0.8) ([#9](https://github.com/meryemcilingir/tonoz/pull/9))
- **realtime:** OperationsHub with server-side groups (0.11) ([#10](https://github.com/meryemcilingir/tonoz/pull/10))
- **maintenance:** scheduled maintenance as hos_platform (0.11b) ([#11](https://github.com/meryemcilingir/tonoz/pull/11))
- **frontend:** frontend foundation infrastructure (task 0.12a) ([#13](https://github.com/meryemcilingir/tonoz/pull/13))
- **property-setup:** settings, floors, room types and rooms (task 1.1) ([#15](https://github.com/meryemcilingir/tonoz/pull/15))
- **reservations:** rate plans, cancellation policies and daily rate grid (task 1.2) ([#16](https://github.com/meryemcilingir/tonoz/pull/16))
- **reservations:** room-type inventory with a 730-day horizon (task 1.3) ([#17](https://github.com/meryemcilingir/tonoz/pull/17))
- **reservations:** availability search with prices per rate plan (task 1.4) ([#18](https://github.com/meryemcilingir/tonoz/pull/18))
- **reservations:** create reservation with R1 optimistic concurrency (task 1.5) ([#19](https://github.com/meryemcilingir/tonoz/pull/19))
- **reservations:** modify and cancel reservations (task 1.6) ([#21](https://github.com/meryemcilingir/tonoz/pull/21))
- **reservations:** room assignment with exclusion constraint (task 1.7) ([#22](https://github.com/meryemcilingir/tonoz/pull/22))
- **front-desk:** check-in as an atomic stay operation (task 1.8) ([#23](https://github.com/meryemcilingir/tonoz/pull/23))
- **front-desk:** walk-in, extension and room move (task 1.9) ([#24](https://github.com/meryemcilingir/tonoz/pull/24))
- **billing:** folios, charges, payments and reversals (task 1.10) ([#25](https://github.com/meryemcilingir/tonoz/pull/25))
- **front-desk:** check-out atomic with the folio (task 1.11) ([#26](https://github.com/meryemcilingir/tonoz/pull/26))
- **front-desk:** minimal night audit with resumable steps (task 1.12) ([#27](https://github.com/meryemcilingir/tonoz/pull/27))
- **housekeeping:** cleanliness dimension, departure and stayover tasks (task 2.1) ([#28](https://github.com/meryemcilingir/tonoz/pull/28))
- **maintenance:** work orders and out-of-order/out-of-service periods (task 2.3) ([#29](https://github.com/meryemcilingir/tonoz/pull/29))
- **insights:** live room board projection with realtime updates (task 2.5, backend) ([#30](https://github.com/meryemcilingir/tonoz/pull/30))
- **insights:** ops timeline projection with catch-up and live feed (task 2.6, backend) ([#31](https://github.com/meryemcilingir/tonoz/pull/31))
- **frontend:** design tokens, light/dark theme and redesigned shell (task 0.12b) ([#33](https://github.com/meryemcilingir/tonoz/pull/33))
- **operations:** Command Center, Room Board and Ops Timeline screens (tasks 2.5, 2.6) ([#34](https://github.com/meryemcilingir/tonoz/pull/34))
- **demo:** template hotel data through the real API on a virtual clock ([#36](https://github.com/meryemcilingir/tonoz/pull/36))
- **front-desk:** reception screens (task 1.13) ([#37](https://github.com/meryemcilingir/tonoz/pull/37))
- **operations:** quiet room rack and ETA in requires attention ([#38](https://github.com/meryemcilingir/tonoz/pull/38))
- Housekeeping and maintenance screens, assignee checks, in-app notifications (2.2, 2.4, 2.7) ([#40](https://github.com/meryemcilingir/tonoz/pull/40))
- **messaging:** one outbox loop per module; F-5 measures the drain ([#41](https://github.com/meryemcilingir/tonoz/pull/41))
- **housekeeping:** H6 — stayovers of an earlier day expire, started ones are kept ([#42](https://github.com/meryemcilingir/tonoz/pull/42))
- **staff:** initial bundle under 500 kB, icon font subset at build time ([#43](https://github.com/meryemcilingir/tonoz/pull/43))
- **platform:** demo sandboxes cloned from frozen templates (2.9) ([#45](https://github.com/meryemcilingir/tonoz/pull/45))
- **demo:** demo shell with real role switch, presets, tour and reset (2.10) ([#46](https://github.com/meryemcilingir/tonoz/pull/46))
- **demo:** tenant isolation playground and CI-verified isolation numbers (2.11) ([#47](https://github.com/meryemcilingir/tonoz/pull/47))
- **staff:** polish pass — load errors, offline banner, 360 px, TR checks, clean local E2E (2.12) ([#48](https://github.com/meryemcilingir/tonoz/pull/48))
- **demo:** Demo environment for the hosted showcase ([#56](https://github.com/meryemcilingir/tonoz/pull/56))
- **demo:** hosted demo template seed step (2.15) ([#57](https://github.com/meryemcilingir/tonoz/pull/57))
- **brand:** rename the product to Tonoz (tonoz.app) ([#58](https://github.com/meryemcilingir/tonoz/pull/58))
- **landing:** prerendered landing page at the site root (2.13) ([#62](https://github.com/meryemcilingir/tonoz/pull/62))
- **demo:** front office manager in the demo role switch ([#63](https://github.com/meryemcilingir/tonoz/pull/63))
- **media:** product video and GIFs recorded in CI (2.14) ([#64](https://github.com/meryemcilingir/tonoz/pull/64))
- **landing:** product video and What's next (finishes 2.13) ([#67](https://github.com/meryemcilingir/tonoz/pull/67))

### Fixes

- **tenancy:** answer a missing tenant context with 401/403 instead of 500 ([#5](https://github.com/meryemcilingir/tonoz/pull/5))
- **staff:** icon names are a compiler-checked type ([#44](https://github.com/meryemcilingir/tonoz/pull/44))
- **insights:** board consumers take the property board lock first (no 40P01) ([#51](https://github.com/meryemcilingir/tonoz/pull/51))
- **e2e:** every test owns its rooms; the suite passes in any order ([#59](https://github.com/meryemcilingir/tonoz/pull/59))

### Infrastructure

- Repository set-up before the first pull request: backend solution and Nx workspace, Vitest, Docker Compose with PostgreSQL, API and Aspire Dashboard, the GitHub Actions workflow with format checks, naming rules, licence and the planning documents (9 direct commits)
- **tenancy:** generic endpoint isolation suite (0.10) ([#8](https://github.com/meryemcilingir/tonoz/pull/8))
- **tenancy:** catalog check for SECURITY DEFINER functions ([#12](https://github.com/meryemcilingir/tonoz/pull/12))
- **seed:** align the template hotel with the design brief ([#20](https://github.com/meryemcilingir/tonoz/pull/20))
- **insights:** timeline payload allow-list, rebuild and GDPR notes ([#32](https://github.com/meryemcilingir/tonoz/pull/32))
- **e2e:** axe accessibility gate for staff screens ([#35](https://github.com/meryemcilingir/tonoz/pull/35))
- **brand:** rename the product to Cortile (Q1, ADR-0019) ([#50](https://github.com/meryemcilingir/tonoz/pull/50))
- **brand:** single source of truth for the product name ([#53](https://github.com/meryemcilingir/tonoz/pull/53))
- **images:** multi-arch hos-api and hos-web images on ghcr.io, production compose ([#54](https://github.com/meryemcilingir/tonoz/pull/54))
- **deploy:** one-shot migrate process before the API starts (2.15) ([#55](https://github.com/meryemcilingir/tonoz/pull/55))

### Docs

- **readme:** showcase README (task 0.13) ([#14](https://github.com/meryemcilingir/tonoz/pull/14))
- Outbox drain after night audit and staff bundle size (measurements) ([#39](https://github.com/meryemcilingir/tonoz/pull/39))
- **design:** 2.12 screenshots from CI, visible work order view toggle ([#49](https://github.com/meryemcilingir/tonoz/pull/49))
- **design:** screenshots retaken after the rename to Cortile ([#52](https://github.com/meryemcilingir/tonoz/pull/52))
- **screenshots:** retake the screenshots after the rename to Tonoz ([#60](https://github.com/meryemcilingir/tonoz/pull/60))
- **roadmap:** tick 2.8 and 2.12, note what remains for 2.13–2.15 ([#61](https://github.com/meryemcilingir/tonoz/pull/61))
- **media:** product video and GIFs ([#66](https://github.com/meryemcilingir/tonoz/pull/66))
- **media:** product video with the live sync poster ([#68](https://github.com/meryemcilingir/tonoz/pull/68))
- **release:** README, changelog and roadmap for v0.1.0 ([#69](https://github.com/meryemcilingir/tonoz/pull/69))

### Detailed notes

#### Added
- Landing page (finishes task 2.13): the product video in a section after the hero (self-hosted MP4 under `/video/`, poster, `preload="none"`, controls, muted, English WebVTT captions) and a "What's next" section with the coming releases v0.2–v1.0, one line each, no dates. The Screenshots workflow now also shoots the whole landing page (light and dark, 1440 and 360 px).
- Product video and GIFs (task 2.14), recorded in CI: the manual **Media** workflow builds the images of the commit, starts the hosted demo's own stack (Demo environment with the template snapshot), and `frontend/tools/media/record-demo.mjs` drives one visitor's sandbox like a real user — Command Center, live sync (the housekeeper's phone in a second browser context beside the receptionist's Room Board), a check-in from the arrivals list to the assigned room, the night audit advancing the business date — with one-line captions in the design tokens. Output under `docs/media/`: a 60–90 s H.264 MP4 (< 8 MB) with poster and WebVTT captions, and three GIFs (< 3 MB each). Every scene waits for what the viewer should see and fails the run before anything is encoded; the workflow then opens a pull request with the files. Pull requests that change the script or the workflow record without committing.
- Demo role switch: **Front office manager** (role `FDM`, seeded in both demo hotels as `frontoffice@`) joins Receptionist, Housekeeper, Technician and Manager in the demo's role bar; the panel opens on the Night Audit. The committed template snapshot already contains the user and the role assignment, and permissions come from the system role template, so no new snapshot was needed. The night audit E2E (F-5) signs in as this role again.
- Landing page (task 2.13) at the site root: one statically prerendered page (`frontend/apps/landing`, Q14) for engineers and hotel operators — hero with the live demo button ("coming soon" until the hosted demo's URL is set) and the source link, four product blocks with real screenshots (Command Center, front desk, housekeeping on the phone, night audit), "How it's built" with six linked decisions, the name line and the footer. The title, description, Open Graph and Twitter tags and the canonical link come from the product name's single source and are in the prerendered HTML; a 1200 × 630 preview image, `robots.txt` and `sitemap.xml` (written from the site URL at build time). Light and dark follow the system; no analytics, no third-party requests, no cookies or storage; self-hosted fonts; WebP screenshots in several widths. The web image serves it for exactly `/`. Checked by the E2E suite (prerendered head, axe in light/dark at 1440 and 360 px with every violation failing, no foreign request) and by Lighthouse CI (performance, accessibility and SEO ≥ 95).
- Night audit screenshots (`docs/design/screenshots/night-audit-{light,dark}.png`), taken last by the Screenshots workflow because the audit moves the hotel to the next day.
- Hosted demo templates (part of 2.15): `deploy/demo/demo-templates.json.gz`, a snapshot of the frozen Aurora and Harbor City Hotel templates (synthetic data, made by the Development seed, manual workflow "Demo templates"), loaded in the Demo environment by the one-shot `seed-templates` process (`template-seeder` service: after the migrator, before the API; a second run is a no-op; refused outside Demo). The snapshot is mounted by `compose.demo.yml` and never part of an image. Every sandbox moves the template's dates to its own today.
- Demo environment for the hosted showcase: `deploy/compose.demo.yml` runs the API as `ASPNETCORE_ENVIRONMENT=Demo` (`appsettings.Demo.json`: sandboxes and the demo role switch on, 3 h lifetime, at most 50 sandboxes, 3 new per IP and hour). The API refuses to start in Demo without those limits and in Production with any demo feature; the virtual clock stays Development-only. The staff app shows a permanent demo notice (EN/TR) from the new anonymous `GET /api/deployment`.
- Production migration step (part of 2.15): `dotnet HospitalityOS.Api.dll migrate` applies every pending migration as `hos_migrator` and exits (0 on success, non-zero on error; a second run applies nothing). `deploy/compose.production.yml` runs it as the one-shot `migrator` service and starts the API only after it completed successfully; the API never gets the migrator credential. Deploy order in `docs/05-delivery/deployment.md`.
- Multi-arch container images (linux/amd64, linux/arm64) published to `ghcr.io/meryemcilingir/hos-api` and `hos-web` by the `Images` workflow (tags `v*` and manual runs; pull requests that touch `deploy/` build and test only). The arm64 images are started under QEMU with the production compose file and checked before anything is pushed. The Dockerfiles build on the runner's own architecture and only the runtime stage is per platform.
- `deploy/compose.production.yml` (+ `deploy/.env.production.example`): the published images, secrets only from `.env`, no build sections, no demo endpoints, no virtual clock; `ProductionComposeTests` keeps it that way.

#### Changed
- The staff app's home (Command Center) moved from `/` to `/command-center`; `/` is the landing page. Every other staff path is unchanged, and `/` inside the app still leads to the Command Center.
- The web image's nginx compresses text responses (gzip).
- The product is named **Tonoz** (toh-NOZ, Turkish for vault; ADR-0019, Q1), domain tonoz.app: wordmark, page titles, head meta, the OpenAPI title and the documentation. The earlier candidate names were dropped because they conflict with existing software brands. Internal identifiers (`HospitalityOS.*`, `hos`, the `hos-api` / `hos-web` images) are unchanged.
- The product name has one source per layer (`PRODUCT_NAME` in the frontend, `Product:Name` in the API); a lint check and an architecture test fail when it is hard-coded anywhere else, so the coming rename is a one-line change per layer.

#### Fixed
- Notification bell: with more than nine unread notifications the bell shows "9+" and now also says "9+ unread" to screen readers (its accessible name contained a different number than the visible text, WCAG 2.5.3; found by the shuffled E2E run, where notifications pile up).
- Staff E2E: tests no longer share the template hotel's free rooms, so the result no longer depends on the order they run in ("No quiet room left"). Tests that need rooms create their own room type and rooms through the API (fixture `ownRooms`, deactivated afterwards); the night audit runs in a demo sandbox of its own. New workflow "E2E shuffled": the suite in five random orders, without retries.
- Room Board: board consumers of one property running in parallel (e.g. a cleanliness change and a check-out of the same room) could deadlock (`40P01`) and, on a property's first events, insert its business date twice (`23505`). Every board consumer now takes the property's board-sequence row lock as its first database operation ("Lock ordering", messaging-and-consistency.md); regression test `BoardLockOrderTests`.

#### Changed
- The product got its own name (Q1, ADR-0019): wordmark, page titles, demo copy, the OpenAPI title and the documentation. The internal code name HospitalityOS / `hos` stays in namespaces, migrations, database roles, CSS prefixes and configuration.

#### Changed
- Polish pass (task 2.12): every page that cannot load says so with a retry (`hos-load-error`) instead of loading forever or looking empty — the front desk pages, availability, reservations and the night audit no longer wait endlessly when the business date cannot be loaded (it is retried every 15 s); a reservation, stay or work order that cannot be loaded is no longer reported as "not found" (only a 404 is). Housekeeping and maintenance lists got a retry button.
- A banner under the header says when the connection is lost (live connection down for 5 s, or the browser offline): what is on screen may be out of date and updates by itself.
- 360 px: the staff header no longer overflows (smaller wordmark, the theme switch moves into the account menu); the demo shell keeps the role and preset bars to one scrollable row each on a phone, so the panel gets most of the screen. Icons in text buttons are spaced like Material's own.
- Turkish translations checked complete by a unit test (same keys, same parameters, nothing left in English) and by an E2E pass over the Turkish screens.

#### Added
- `npm run e2e:clean` (in `frontend/`): the E2E suite on a clean Docker Compose project of its own (new database, demo seed for today, own ports), removed afterwards; the development stack keeps running.

#### Added
- Tenant Isolation Playground (task 2.11, `/demo/isolation`): Aurora and Harbor City Hotel side by side in their accent colours; Aurora's receptionist asks for a Harbor reservation and gets 404 (request and answer shown, token masked); read-only SQL as the application role without a tenant context sees 0 rows (`GET /api/demo/sandboxes/{id}/diagnostics/rls`, demo-only); the isolation suite's CI numbers. Guided tour step 7.
- `frontend/apps/staff/public/tenant-isolation.json`, written and verified by the isolation suite; the README badge is generated from it.

#### Fixed
- A demo role switch racing a reset answered 500; the switch and `platform.delete_demo_tenant` now lock the demo users in a fixed order (404 instead). Reset keeps the old sandbox until the new one exists.

#### Added
- Demo shell (task 2.10, ADR-0007): `/demo` start page (linked from sign-in), role bar with real sign-ins (`POST /api/demo/sandboxes/{id}/switch-role`: Receptionist, Housekeeper, Technician, Manager — real tokens, real permissions), side-by-side presets "Check-out → Housekeeping" and "Out-of-order conflict", one panel with tabs on a phone, 6-step guided tour, "resets in … h … min" banner with Reset (`DELETE /api/demo/sandboxes/{id}`). Demo endpoints exist only in demo mode (T6, tested).

#### Security
- The staff app can be framed by its own origin only (`SAMEORIGIN`, `frame-ancestors 'self'`), for the demo panels.

#### Added
- Demo sandboxes (task 2.9, ADR-0006, ADR-0018): `POST /api/demo/sandboxes` clones the frozen demo templates — the template hotel and its sibling **Harbor City Hotel** (new demo tenant: 24 rooms, London, GBP, a week of history) — into two new demo tenants with every date moved to today, in 0.8–1.0 s (measured in the compose stack); every sandbox shows the design brief's exact picture. 3 h lifetime, clean-up every 5 minutes, at most 50 active sandboxes (the oldest goes), 3 new sandboxes per IP and hour. Demo endpoints exist only with `Demo:Enabled` (rule T6, tested).
- Tenant accent colours: `platform.tenants.accent_light/accent_dark`, in the session response (`tenants[].accent`, additive) and applied by the staff app through the contrast-checked accent mechanism; Aurora bronze, Harbor blue.
- Demo users `technician@aurora.test` (TEC) and `manager@aurora.test` (GM) for the role switch.

#### Security
- Rate limiting per client IP: login 10/min, refresh 30/min, new demo sandboxes 3/h (429 `rate_limit.exceeded` with `Retry-After`); the client address comes from `X-Forwarded-For` only from configured proxies.
- `audit.security_events`: login succeeded/failed (reason code, never the e-mail of an unknown account), refresh-token reuse, demo sandbox created/deleted — insert-only for the application role.

#### Changed
- Staff app start-up: initial JavaScript 604 → 396 kB (SignalR loads after sign-in; Material form-field defaults moved to the lazy app route) and the icon font 1.1 MB → 24 kB (subset to the icons in use at build time, ADR-0017). CI fails the build above 500 kB initial JS or 100 kB icon font.
- Outbox delivery runs one loop per module outbox: a slow consumer or a failing outbox holds back only its own module's events. After a night audit Billing's charges are delivered within 40 ms instead of ≈ 1 s (performance-measurements.md §1). F-5 records the outbox drain time on every E2E run.
- Stayover cleaning (H6): when the business date advances, yesterday's stayovers that never started are closed as `Expired` (new task status, additive) and the new day's stayover opens; a stayover already in progress is kept, its room stays `Cleaning` and gets no second stayover. Departure cleans never expire.

#### Added
- Housekeeping screens (task 2.2): **My tasks** for the housekeeper's phone (priority order with today's arrival ETA, one large button to take, start and complete) and **Tasks & inspection** for supervisors (assign, pass/fail with notes for the touch-up). Task lists rank a room expecting a guest today first (+30), earliest ETA first; `arrivalToday` and `expectedArrivalTime` on cleaning tasks (additive).
- Maintenance screens (task 2.4): **Work orders** (mine / all, assign, report a problem), the technician's **work order detail**, **Out of order & service** (periods with the reservations they affect, block a room, return to service, "work done — return?" and "out of service for long" marks). `GET /api/work-orders/{id}`, `GET /api/work-orders/assignees`, `GET /api/housekeeping/tasks/assignees`, `GET /api/reservations/room-conflicts`.
- Notifications module (task 2.7): bell and panel with unread count, live; notifications for task and work-order assignments, conflicts (critical for out of order), rooms ready for today's arrival, "return to service?" when a blocked room's work order is done, and long open-ended out-of-service periods. `GET /api/notifications`, `POST /api/notifications/{id}/read`, `POST /api/notifications/read`; permission `notifications.view` for every staff role.
- Events: `maintenance.work-order-assigned`, `maintenance.room-out-of-service-prolonged`; additive `readyForArrival` on `housekeeping.room-cleanliness-changed`, `openPeriodId` on `maintenance.work-order-completed`. Property setting `oosWarningDays` (default 7). Realtime department groups with `housekeeping.tasks-changed` and `maintenance.work-orders-changed`.
- Playwright F-2 (check-out to clean room, housekeeper at 360 px) and F-3 (out of order with conflict and reassignment); axe checks for every new screen.

#### Fixed
- Icon names are checked by the compiler: `hos-icon` accepts only `IconName` (every icon of the installed font, generated from its glyph names), so a misspelt icon or a name built at runtime fails the build instead of rendering as missing from the subset font; casting to `IconName` and `$any()` in templates are lint errors (ADR-0017). The Reservations icon used the alias `book_online` and now uses its canonical name `mobile_ticket`.

#### Security
- Housekeeping and Maintenance check every assignee on the server through Identity: only a user with the executing permission in the same tenant and property can be assigned (422 otherwise).

#### Changed
- Room rack (Command Center, Room Board): "colour = meaning" — Clean is neutral, Inspected only a light neutral accent, colour only for Dirty, Cleaning, OOO, OOS, DND and MUR; only OOO fills the cell. Cells have one height with short labels (Occ, Vac, Dirty, Clng., Clean, Insp.) and corner icons for due in/out, VIP and conflict (legend extended); the full state is the tooltip and accessible name.
- Requires attention: a dirty arrival shows the guest's ETA ("208 — due 15:20, still dirty") and an Overdue mark once it has passed; overdue first, then by ETA.

#### Added
- `reservations.room-assigned` carries `expectedArrivalTime`; the room board entry returns `expectedArrivalTime` for today's arrival (both additive).

#### Added
- Front desk screens (task 1.13): dashboard, availability calendar, reservations list, new reservation wizard, reservation detail with room assignment and check-in, stay with folio, night audit wizard; check-in, check-out, walk-in, extend, room move, payment, charge and reversal dialogs; EN/TR. Playwright flows F-1, F-4, F-5 and axe checks for every new page.
- `GET /api/room-type-inventory` nights carry the base plan's price (`baseRate`, additive).
- `idempotencyKeyInterceptor` / `idempotent(key)` in `shared/auth`; `.warning-status` utility class.

#### Changed
- Command Center: "Expected arrivals" counts every arriving reservation, also those without a room; the room panel shows the guest, the stay dates, tonight's rate and the balance, with a link to the stay.

#### Added
- Demo template data through the real API (template part of task 2.9, ahead): the API's `seed-demo` process mode (Development only; refuses to start elsewhere) runs on a virtual clock and plays 30 days of Aurora Boutique Hotel — ~120 reservations, in-house guests, folios with room charges from a night audit every night, housekeeping, OOO/OOS and the 108 conflict — up to the design brief's picture; on later days it rolls forward. Compose service `seed` runs it before the API; `scripts/seed-dev` reruns it. New project `HospitalityOS.Simulation` (virtual clock, actor sessions, outbox quiescence, hotel operations) — the core of the simulator (3.11).
- `expectedArrivalTime` on reservations (create and read, additive).
- `GET /api/reservations?arrivalFrom&arrivalTo&departureFrom&departureTo&status` and `GET /api/stays?departure` (in house).
- Staff users of the dev seed: front office manager, housekeeping supervisor, housekeeper, maintenance supervisor.

#### Added
- Automated accessibility gate: axe-core (`@axe-core/playwright`, MPL-2.0, devDependency) checks every staff screen in light and dark theme at 1440 and 360 px in the E2E workflow; serious or critical violations fail CI.

#### Added
- Live operations screens (tasks 2.5, 2.6): Command Center as the home page (KPI strip, 42-room rack by floor with legend, requires-attention list, selected room panel with stay and folio totals, housekeeping today, today's timeline), Room Board (filters by floor, room type and every dimension, room panel), Ops Timeline (live feed, filters, `afterSequence` catch-up, EN/TR summaries per event). Live cell highlight (reduced-motion aware); resync after reconnect. Header shows business date, property time zone and local time.
- `GET /api/business-day` returns the property's `timeZoneId` (additive).

#### Changed
- Design tokens: `--color-live` and the light `--color-clean-clean` text colour are `#2A744A` (WCAG AA for 12 px status text on every cell background); design-tokens.md records why the root font size stays 16 px.
- Dev seed: the receptionist works only at Aurora Boutique Hotel and lands there after sign-in; the owner (organisation level) is the picker user.
- "Dashboard" is now "Command Center"; the empty placeholder with phase and permission counts is gone (CLAUDE.md: no developer information in user screens).

#### Added
- Frontend design foundation (task 0.12b): design tokens from `docs/design/design-tokens.md` as CSS variables (light/dark, room states per dimension, spacing, radius, typography, elevation, motion) in the new lib `shared/design-tokens`; Tailwind `hos-*` utilities with the default palette removed; Angular Material themed only through `--mat-sys-*` and component tokens; `ThemeService` (stored choice or system preference) and a WCAG-AA-checked tenant accent mechanism; self-hosted fonts (Cormorant Garamond, IBM Plex Sans/Mono) and Material Symbols (`hos-icon`); redesigned shell (header, permission-filtered sidebar, account menu, mobile drawer), login and property picker; E2E for the runtime theme switch.

#### Changed
- Ops Timeline payload is an allow-list per TL event: guest identifiers and staff free text (room-move, reversal and OOO/OOS reasons) never reach the timeline; the room-move summary no longer carries the reason. Tests require every TL event field to be classified.
- Docs: Insights rebuild is a manual maintenance job (orchestrator) planned for phase 5; GDPR erasure (6.3) covers the timeline; CLAUDE.md asks to verify the build in deliberate break attempts.

#### Added
- `property.settings-changed` carries the property's `timeZoneId` (additive).
- Ops Timeline backend (task 2.6): one entry per TL event with its own per-property sequence, i18n summary key and arguments, actor, room and payload; `GET /api/insights/timeline` with `afterSequence` catch-up; live feed `insights.timeline-entry-added`; daily 90-day retention job.

#### Added
- Live Room Board backend (task 2.5): Insights module (schema `insights`) projecting occupancy, cleanliness, operational state (and privacy `None`) per room from events, with arrival/departure flags for the business date, `Vip` and `Conflict` flags and its own sequence; `GET /api/insights/room-board`; `insights.room-board-changed` pushed to the board group. New event `reservations.room-unassigned`.

#### Changed
- Realtime hints sent inside a unit of work leave only after the commit (`DbSession.AfterCommitAsync`); a rollback sends nothing.

#### Added
- Maintenance module (task 2.3): work orders (`/api/work-orders`) and out-of-order / out-of-service periods (`/api/maintenance/periods`, return to service) with an exclusion constraint per room; events `maintenance.work-order-created`, `-completed`, `room-operational-status-changed`. Reservations applies M1 (inventory), M2 (conflicts: `RoomOutOfOrder` critical, `RoomOutOfService` warning, with `roomId`), M3 (no assignment into a blocked period) and M5 (early return); reservation segments carry `blockedBy`. FrontDesk's check-in is blocked by Maintenance's state on the business date (M4).

#### Changed
- Rule M2 covers out-of-service rooms as well (owner).

#### Added
- Housekeeping module (task 2.1): cleanliness dimension (H2), departure tasks from check-out and room moves (H1), daily stayover tasks when the business date advances, claim/assign/start/complete with first-claim-wins (H3), inspections (failed → touch-up); `/api/housekeeping/rooms` and `/api/housekeeping/tasks`; events `housekeeping.cleaning-task-created`, `-assigned`, `-completed`, `room-cleanliness-changed`. FrontDesk's room readiness port queries Housekeeping (F1 dirty-room warning); the dev seed starts every template room `Clean`.

#### Fixed
- A check-out right after the check-in could answer 500 when Billing's consumer opened the folio at the same moment; the folio is now opened with `ON CONFLICT DO NOTHING` and taken over.

#### Added
- Minimal night audit (task 1.12): `POST /api/night-audits` (+ `resume`, `GET`), five persisted steps each in its own transaction — lock the business day, mark no-shows with the snapshot penalty (F10), emit room charges (posted once by Billing, B3), snapshot daily figures, advance the business date (F8); events `frontdesk.room-charge-due`, `business-date-advanced`, `night-audit-completed`, `reservations.reservation-no-show`; local business date copies in Reservations and Billing.

#### Fixed
- PostgreSQL errors wrapped by Npgsql's execution strategy (e.g. a deadlock between conflicting room assignments) are recognised: a lost race answers 409 instead of 500.

#### Added
- Check-out (task 1.11): `POST /api/stays/{id}/check-out` (idempotent) closing the folio with balance 0 atomically (ADR-0016, `IBillingApi`); `frontdesk.stay-checked-out`; Reservations checks the line out and releases the remaining nights of an early departure (F7).

#### Added
- Billing module (task 1.10): folios opened from check-in, charges, payments, reversals (`/api/folios`, idempotent commands), B1–B6 with the insert-only ledger enforced by grants; permission `folio.reverse-above-limit` (FDM, GM) for reversals above the limit; events `billing.folio-opened`, `charge-posted`, `payment-recorded`, `entry-reversed`.

#### Changed
- Architecture test: the synchronous dependency graph counts non-event Contracts types only; consuming integration events is asynchronous.

#### Added
- Walk-in, extension, room move (task 1.9): `POST /api/stays/walk-in` (idempotent), `POST /api/stays/{id}/extension` (proposes rooms when the current one is taken), `POST /api/stays/{id}/room-move`; atomic with Reservations (ADR-0016) and tested for rollback from both sides; events `frontdesk.stay-extended`, `frontdesk.stay-room-moved`; shared `ReservationBooking`.

#### Added
- FrontDesk module and check-in (task 1.8): `POST /api/stays` (idempotent, `stays.check-in`), `GET /api/stays/{id}`, `GET /api/business-day`; business day per property, stays, occupancy dimension, audited dirty-room override (F1), room readiness port for M4/F1 (phase 2 connects Housekeeping/Maintenance); events `frontdesk.stay-checked-in`, `frontdesk.room-occupancy-changed`; `IReservationsApi` (Reservations part of check-in).
- ADR-0016: stay lifecycle operations are atomic (supersedes ADR-0004); test helpers for fault injection (per-tenant triggers).

#### Added
- Room assignment (task 1.7): assign/unassign/suggest per reservation line (`reservations.assign-room`), R6 exclusion constraint on `reservations.room_assignments` (btree_gist) translated to 409, R7 recorded type changes, `reservations.room-assigned`; modification and cancellation keep or release rooms; `IPropertySetupApi.GetRoomsAsync`.

#### Added
- Modify and cancel reservations (task 1.6): `PUT /api/reservations/{id}` (row version, net release-and-reconsume R5, pricing rule R10), `POST /api/reservations/{id}/cancellation` (R4 penalty from the snapshot policy, recorded as due); events `reservations.reservation-modified` and `reservations.reservation-cancelled`; rule R10 in business-rules.md.

#### Changed
- Template hotel aligned with the design brief: STD ×16, SUP ×10, DLX ×10, FAM ×4, STE ×2 (204 Deluxe at EUR 142 per night, 207 Superior); flat BAR prices; the seed upserts structure, prices and inventory so older local databases converge.
- `main` is protected: pull request required, CI checks Backend, Frontend and Staff E2E must pass, admins included, linear history, no force pushes.
- Roadmap 1.8 and 1.12: Reservations switches from the property's calendar date to the business date once FrontDesk has it.

#### Added
- Create reservation (task 1.5): `POST /api/reservations` (Idempotency-Key) with R1 optimistic concurrency on `xmin` (savepoint per attempt, 3 retries, then `reservations.no_availability`), price and cancellation-policy snapshots (R3), R9 check, booker snapshot on the reservation (owner decision; personal data, not audited, not in events), `reservations.reservation-created`; `GET /api/reservations/{id}`. Test: 20 parallel requests for the last room → exactly one success.

#### Changed
- Roadmap 6.3 and the retention policy: erasure must also anonymise the booker snapshot on reservations.

#### Added
- Availability search (task 1.4): `GET /api/availability` — room types fitting the party (R9) with rooms left over all nights (R1, R2) and total + nightly price per sellable rate plan with its cancellation policy; p95 < 300 ms test on the template hotel (measured 31 ms).

#### Added
- Room-type inventory (task 1.3): `reservations.room_type_inventory` with `xmin` concurrency token for R1; 730-night horizon created and recounted from PropertySetup's events (Reservations inbox), conflicts published as `reservations.inventory-conflict-detected`; `GET /api/room-type-inventory`; dev seed inventory for 42 rooms.
- Scheduled per-property commands (`AddPropertyJobs`, `AddPropertyJob<TCommand>`, settings `Scheduling`): the daily inventory horizon job; `hos_platform` reads only `tenant_id, property_id` of the inventory (column-level grant, tested).

#### Added
- Reservations module (task 1.2): cancellation policies, rate plans (one base plan BAR per property + derived percent-off plans), daily rate grid per room type × date range with weekday selection (`/api/cancellation-policies`, `/api/rate-plans`, `/api/rate-plans/{id}/daily-rates`, permission `rates.manage`); dev seed with 3 policies, 3 plans and 730 days of BAR prices.

#### Changed
- API JSON serialises enums as their names; OpenAPI descriptions use LF line endings on every platform.
- Tenant isolation suite: request bodies fill lists, nested records and money fields with valid values; tenant A is a configured hotel.

#### Added
- PropertySetup (task 1.1): property settings (time zone, currency fixed after first configuration, check-in/out, languages, inspection, charge-to-room, reversal limit as `Money`), floors, room types and rooms (`/api/property-settings`, `/api/floors`, `/api/room-types`, `/api/rooms`, permission `property.setup.manage`), soft deactivation of rooms, static in-room QR codes; events `property.room-type-changed`, `property.room-changed`, `property.settings-changed` through the module's outbox; `IPropertySetupApi` for other modules; `MoneyDto` (amount as string) and `TenancyErrors.PropertyContextMissing` in BuildingBlocks.
- Template hotel **Aurora Boutique Hotel** in the dev seed (3 floors, 42 rooms, 5 room types); a test loads the seed against the migrated schema.

#### Changed
- Dev seed: "Aurora Istanbul" renamed to "Aurora Boutique Hotel"; E2E updated.
- Tenant isolation suite covers B's floors, room types and rooms; its probe strings pass field validation so foreign ids reach the handlers. Integration tests use a 60 s connect timeout.

#### Changed
- README rewritten as the project showcase (task 0.13): built vs. planned highlights, Mermaid architecture diagram, stack, how to run with the dev seed, tests, CI/E2E/test/tenant-isolation badges, ADR links, roadmap and licence note.

#### Added
- Frontend foundation, infrastructure part (task 0.12a): Nx libraries `shared/api-client`, `shared/auth`, `shared/realtime`, `shared/i18n`, `shared/ui`, `shared/util`, `staff/shell` with unit tests; staff app with login (access token in memory), refresh via the httpOnly cookie (ahead of expiry, on 401 with one shared refresh and one retry, at startup), logout, property picker, permission directive `*hosHasPermission` and route guards, Transloco EN/TR with runtime switch, SignalR connection service with automatic reconnect, restarts with backoff, resync hook and a status indicator, empty dashboard.
- Generated API client (Q5: ng-openapi-gen) from the committed OpenAPI contract; backend test `ApiContractTests` keeps the contract current, CI fails on a stale client.
- OpenAPI document (`Microsoft.AspNetCore.OpenApi`, `/openapi/v1.json` in Development) with bearer scheme and ProblemDetails `code`/`traceId`.
- `GET /api/me/permissions`; tenant and property names in every session response (`Platform.Contracts.ITenantDirectory`, definer function `platform.directory_names`, ADR-0013 §9).
- Angular Material + CDK (ADR-0015) and Tailwind CSS v4; neutral theme until task 0.12b; lint rule restricting `@angular/material` imports to `libs/shared/ui`.
- Staff app container (`deploy/web.Dockerfile`, unprivileged nginx proxying `/api` and `/hubs`) in Docker Compose on port 4200.
- Idempotent development seed (`scripts/seed-dev.sh`/`.ps1`, `scripts/seed/dev-seed.sql`).
- Playwright E2E "login → property selection → empty dashboard → logout" (plus wrong password, language switch) and the `E2E` GitHub Actions workflow.

#### Changed
- Q2 revised: Angular Material + CDK instead of PrimeNG, whose version 22 left the MIT licence (ADR-0015).
- HTTP JSON numbers are strict (no numbers from strings), so the contract describes integers as integers.
- Roadmap: task 0.12 split into 0.12a (infrastructure) and 0.12b (design).

#### Added
- Catalog test over every `SECURITY DEFINER` function: fixed `search_path` (no `$user`/`public`, `pg_temp` last) and no `EXECUTE` for `PUBLIC`.

#### Added
- Scheduled maintenance (task 0.11b, Q9, ADR-0014): `BackgroundService` + `PeriodicTimer` as `hos_platform` creating audit partitions for the current and next 3 months, deleting expired idempotency records and outbox rows processed more than 7 days ago; settings under `Maintenance`.
- ADR-0014; Q9 resolved.

#### Changed
- `audit.create_monthly_partition` is `SECURITY DEFINER` and executable by `hos_platform`; `hos_platform` may delete expired idempotency records and processed outbox rows.
- realtime.md: realtime catch-up uses the Ops Timeline's own sequence, not the per-module outbox sequence.

#### Added
- Realtime skeleton (task 0.11, rule T3): SignalR `OperationsHub` at `/hubs/ops` (server → client only) with groups derived from token claims and resolved permissions (user, property/timeline, board); `IRealtimeNotifier` addressing only the sender's own tenant and property; access token via `access_token` on `/hubs/*`.
- `TenantClaims` shared by the tenant middleware and the hub; `ScopePrincipal` for scopes without their own HTTP request.
- Realtime isolation tests with real `HubConnection`s (`Microsoft.AspNetCore.SignalR.Client`, test only).

#### Changed
- The endpoint isolation suite tries endpoints without method restriction with GET and POST.

#### Added
- Outbox/inbox messaging (task 0.8, ADR-0003, rules E1–E4, T4): `IIntegrationEvent`, `IIntegrationEventPublisher` (outbox row in the command's transaction + `NOTIFY` on commit), `IIntegrationEventHandler<T>`; `OutboxProcessor` claiming with `FOR UPDATE SKIP LOCKED` and a lease as `hos_platform`, handling each message per consumer in its own `hos_app` unit of work with the message's tenant, correlation and causation, inbox deduplication, exponential backoff with jitter, `Failed` after max attempts; background service with `LISTEN/NOTIFY` and polling fallback; migration helpers `CreateOutbox`/`CreateInbox`.
- Failed events administration: `GET /api/outbox-messages`, `POST /api/outbox-messages/{id}/replay` (`platform.outbox.manage`).
- Outbox readiness check (Degraded on lag or failed messages).
- Database role `hos_platform` (BYPASSRLS, rights only on outbox tables) in the init script; `ConnectionStrings:Platform`.

#### Changed
- New required secret `HOS_PLATFORM_PASSWORD`; existing local databases need `docker compose down -v` once.

#### Added
- Tenant isolation suite (task 0.10): every endpoint of the API is called with tenant A's real session and tenant B's ids in route and body; fails on 5xx, B data in a response, success with B's ids, any change of B's rows (superuser checksum), or a route parameter without a known foreign resource. Writes `tenant-isolation-report.md`, shown on the CI run summary.
- `TestEndpoints` match route templates with parameters and expose the mapped endpoints.

#### Added
- Idempotency (task 0.9, rule E5): `IIdempotentCommand`, `Idempotency-Key` middleware, idempotency behaviour inside the command's transaction (advisory lock → 409 for in-flight duplicates, 422 for a different payload, replay of the stored result with `Idempotent-Replayed: true`, 24 h retention), table `idempotency.idempotency_records` with forced RLS.
- Audit log (task 0.9): `[Audited]`/`[NotAudited]`, `SaveChanges` interceptor on every module DbContext writing before/after of changed properties in the command's transaction; `audit.audit_logs` partitioned by month with a default partition, forced RLS on parent and partitions, append-only for the application role.
- Scoped `ICorrelationContext` (correlation id for audit entries and, later, events).
- Test project `HospitalityOS.BuildingBlocks.IntegrationTests` (probe schema, idempotency and audit tests).

#### Changed
- Dispatcher pipeline order: logging → validation → transaction → idempotency → handler.

#### Added
- Identity (task 0.7, ADR-0013): login (`POST /api/sessions`), refresh-token rotation with reuse detection (`POST /api/sessions/current/refresh`), logout (`DELETE /api/sessions/current`) and property selection (`POST /api/sessions/current/select-property`); JWT access tokens (HS256, 15 min, `sub`/`sid`/`tid`/`pid`/`platform`), refresh token in an httpOnly Secure SameSite=Strict cookie, stored hashed, single use; ASP.NET Core Identity password hasher and default lockout.
- `identity` schema: global `users`, `sessions`, `refresh_tokens`; tenant-scoped `memberships` and `role_assignments` with forced RLS plus the read-only `own_rows_read` policy on `app.user_id` (migration helper `EnableOwnRowsRead`).
- `ITenantlessRequest` dispatcher marker and tenant-less unit of work (`DbSession.BeginTenantlessAsync`, `ActAsUserAsync`), rule T7; architecture test limiting it to the four sign-in requests.
- Permission catalog (`BuildingBlocks.Authorization.Permissions`), system role templates for the 12 roles (tested against the documented matrix), scoped role assignments, `RequirePermission` endpoint policy with per-request permission resolution, and a startup check that every endpoint declares a permission or a pinned exemption.
- `Platform.Contracts.IPropertyRegistry` (is a property an active property of the current tenant).
- `ErrorType.Unauthorized` (401); ProblemDetails codes `auth.unauthenticated`, `auth.permission_denied`, `auth.invalid_credentials` and the other sign-in codes.
- `UserId` in the log scope and request span.
- Test infrastructure: real JWT in integration tests (`TestTokens`), `TestEndpoints`, `IdentitySeed`; new test project `HospitalityOS.Modules.Identity.Tests`; table classification test (tenant-scoped or explicitly tenant-less).

#### Changed
- New required secret `HOS_JWT_SIGNING_KEY` in `.env` (`Auth__Jwt__SigningKey`); the API refuses to start without a key of at least 256 bits.
- `Microsoft.Bcl.Cryptography` pinned to 10.0.16 (transitive via JwtBearer; advisory GHSA-jhxf-6qff-p2jg on 10.0.2).

#### Removed
- The test-only authentication handler of task 0.6.

#### Fixed
- A request without a tenant context no longer ends in HTTP 500: the fallback authorization policy answers 401 `auth.unauthenticated` without credentials and 403 `tenant.context_missing` when the token carries no valid tenant; tenant-less database access inside the code stays a 500 `server.unexpected_error`.

#### Changed
- The API no longer connects as the PostgreSQL superuser: `hos_app` (no superuser, no `BYPASSRLS`, owns nothing) for requests, `hos_migrator` for migrations; new `.env` keys `HOS_MIGRATOR_PASSWORD`, `HOS_APP_PASSWORD`; existing local volumes need `docker compose down -v` once (ADR-0012).
- `Microsoft.Extensions.*.Abstractions` pinned to 10.0.16 to match EF Core.
- `FakeClock` moved to the shared test helper project `HospitalityOS.Testing`.
- Transaction and idempotency pipeline behaviours moved from task 0.4b to 0.6 and 0.9 (they need the database).
- Test methods are exempt from the Async suffix naming rule.
- Naming rules now fail the build (IDE1006 enforced); constants are PascalCase.
- Aspire Dashboard image pinned to 13.6.5 instead of `latest`.

#### Added
- Tenant context and row-level security (task 0.6, ADR-0012): tenant from `tid`/`pid` claims (fail closed when missing or malformed); scoped unit of work `DbSession` with `SET LOCAL app.tenant_id`; read-write transaction behaviour for commands (commit on success only) and read-only for queries; EF Core tenant transaction interceptor and transaction guard; `ModuleDbContext` with tenant query filters; migration helper `EnableTenantRowLevelSecurity` (enable + force + fail-closed policy); startup migrations in development.
- Platform persistence: `PlatformDbContext`, `platform.tenants` and `platform.properties` with forced RLS (first migration).
- Database role init script `deploy/postgres/init/01-roles.sh`, used by Docker Compose and Testcontainers.
- Integration test infrastructure (`HospitalityOS.IntegrationTests.Shared`: Testcontainers PostgreSQL, `ApiFactory`, test authentication handler) and suites `HospitalityOS.TenantIsolationTests` (roles, forced RLS, migration test, unit of work, claims → RLS over HTTP, pooled-connection leakage) and `HospitalityOS.Modules.Platform.Tests` (T1 query filters, persistence).
- `dotnet-ef` as a local tool.
- Module skeletons (task 0.5): Platform, Identity and PropertySetup, each as a module project and a `.Contracts` project, registered in the host (`Add<Module>Module()`, `Map<Module>Endpoints()`); module docs in `docs/03-modules/`.
- Architecture tests (`HospitalityOS.ArchitectureTests`, NetArchTest): modules depend on each other only through Contracts, only `<Module>Module` is public, Contracts free of EF Core/ASP.NET Core/infrastructure, nothing depends on the host, building blocks know no module, domain free of persistence/web, acyclic sync module graph; deliberate violating samples prove the rules fail.
- Dispatcher with pipeline behaviours (task 0.4b, ADR-0008): `ICommand`/`IQuery` with exactly one handler each, `IDispatcher`, assembly scanning for handlers and FluentValidation validators; logging behaviour (scope `Module`/`RequestName`, no request content) and validation behaviour (`request.validation_failed` with camelCase field errors); one OpenTelemetry span per request.
- `Result` → RFC 9457 ProblemDetails mapping with `code`, `errors` and `traceId`; `ErrorType` → 400/403/404/409/422; unhandled exceptions → 500 `server.unexpected_error`.
- Serilog structured JSON logging (OTLP export kept), request summary logging and `X-Correlation-Id` middleware.
- BuildingBlocks primitives (task 0.4a): `Result`/`Result<T>` and typed `Error` (`Validation`, `Forbidden`, `NotFound`, `Conflict`, `BusinessRule`; codes `<area>.<snake_case>`), `Money` value object (B4 scale and range, currency mismatch throws, half-away-from-zero `Multiply`), `IClock` with `SystemClock`.
- First backend test project `HospitalityOS.BuildingBlocks.Tests` (xUnit v3 on Microsoft.Testing.Platform); runs in CI.
- GitHub Actions CI (task 0.3): backend build + test and frontend lint + test + build on every push and pull request, with NuGet/npm caching and cancellation of superseded runs; CI badge in README. Formatting is checked in CI (`dotnet format --verify-no-changes`, `nx format:check`).
- Repository skeleton (task 0.1): .NET 10 solution `backend/HospitalityOS.slnx` with Host and BuildingBlocks projects, common build settings (nullable, built-in analyzers, code style enforced in build, warnings as errors), central package management and pinned SDK.
- Nx workspace `frontend/` with Angular apps `staff`, `guest`, `landing` (standalone, zoneless, strict) and Playwright e2e projects `staff-e2e`, `guest-e2e`; tag-based module boundary rules.
- Root `.editorconfig`.
- Docker Compose stack (task 0.2): PostgreSQL 18, API image (multi-stage, non-root, Alpine + ICU/tzdata), Aspire Dashboard; secrets from `.env`, ports bound to localhost.
- API health probes `/health/live` and `/health/ready` (PostgreSQL) and OpenTelemetry export (traces, metrics, logs) via OTLP.
- Frontend unit testing with Vitest (Q15) via Angular's unit-test builder; one sample test per app.

[Unreleased]: https://github.com/meryemcilingir/tonoz/compare/v0.4.1...HEAD
[0.4.1]: https://github.com/meryemcilingir/tonoz/compare/v0.4.0...v0.4.1
[0.4.0]: https://github.com/meryemcilingir/tonoz/compare/v0.3.0...v0.4.0
[0.3.0]: https://github.com/meryemcilingir/tonoz/compare/v0.2.0...v0.3.0
[0.2.0]: https://github.com/meryemcilingir/tonoz/compare/v0.1.1...v0.2.0
[0.1.1]: https://github.com/meryemcilingir/tonoz/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/meryemcilingir/tonoz/releases/tag/v0.1.0
