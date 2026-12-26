# Screenshots

## Polish pass (task 2.12, 2026-12-16; retaken 2026-12-18 after the rename to Tonoz, ADR-0019; retaken 2026-12-26 for v0.2)

Every file here was retaken by the **Screenshots** workflow (`.github/workflows/screenshots.yml`, started by hand): the
Docker Compose stack with today's demo seed, then `frontend/tools/screenshots/take-screenshots.mjs` (Playwright,
Chromium, reduced motion). Desktop shots are 1440 × 900 px, phone shots 360 × 780 px at 2× pixel density. The data is
the template hotel (Aurora Boutique Hotel) as the seed plays it up to the moment of the run, so figures differ a little
from the design brief; the exact brief picture is what a demo sandbox shows. To refresh them: run the workflow,
download the artifact "screenshots" and replace the files.

| File | Screen | Signed in as |
|---|---|---|
| `command-center-{light,dark}.png`, `command-center-{light,dark}-360.png` | Command Center | Manager |
| `command-center-tr-light.png` | Command Center in Turkish | Manager |
| `room-board-{light,dark}.png` | Room Board | Manager |
| `ops-timeline-{light,dark}.png` | Ops Timeline | Manager |
| `front-desk-{light,dark}.png` | Front Desk | Front office manager |
| `housekeeping-tasks-{light,dark}.png` | Tasks & inspection | Housekeeping supervisor |
| `out-of-order-{light,dark}.png` | Out of order & service | Manager |
| `my-tasks-{light,dark}-360.png`, `my-tasks-tr-{light,dark}-360.png` | My tasks on the phone (EN, TR) | Housekeeper |
| `work-orders-{light,dark}-360.png` ("Mine", empty), `work-orders-all-{light,dark}-360.png`, `work-order-detail-{light,dark}-360.png` | Work orders (the chosen view filled) and one order on the phone | Maintenance supervisor |
| `state-error-offline-light.png`, `state-error-offline-light-360.png` | A list that could not be loaded (Try again) under the "Connection lost" banner | Housekeeper |
| `demo-shell-{light,dark}.png`, `demo-shell-{light,dark}-360.png` | Demo shell: three panels side by side; on the phone one panel with tabs and the bars as scrollable rows | Visitor |
| `isolation-playground-light.png` | Tenant Isolation Playground after "Run the query" | Visitor |
| `night-audit-{light,dark}.png` | Night Audit after a completed run (added 2026-12-22 for the landing page; shot last, since the audit moves the hotel to the next day) | Front office manager |
| `demo-room-service-{light,dark}.png` | v0.2: the demo hotel 26 s into *Room service evening* at 60× (paused for the shot), preset "Room service": kitchen display, runner, F&B report (added 2026-12-26; the landing page's "A living hotel, live") | Visitor |
| `demo-guest-requests-{light,dark}.png` | v0.2: *Busy morning* at 60×, preset "Guest requests": the request queue, the housekeeper's phone, the Ops Timeline with the v0.2 events | Visitor |
| `dining-menu-{light,dark}.png` | v0.2: Room service → Menu | F&B manager |
| `settings-requests-{light,dark}.png` | v0.2: Settings → SLA & routing | Manager |
| `settings-rooms-{light,dark}.png` | v0.2: Settings → Rooms & QR cards | Manager |
| `landing-{light,dark}.png`, `landing-{light,dark}-360.png` | The landing page at the site root, the whole page (added 2026-12-23 for the design review; the theme follows the system) | Nobody (public) |

What the 2.12 pass changed on these screens: load errors with a retry instead of endless skeletons, the connection-lost
banner, a phone header that fits 360 px (theme switch in the account menu), the demo shell's compact phone bars, and
spaced icons in text buttons.

## Earlier passes (tasks 2.5, 2.6, rack redesign)

The notes below describe the earlier shots of the same screens; the files were replaced by the 2.12 set.

Taken on 2026-12-14 from the Docker Compose stack, signed in as `reception@aurora.test` at Aurora Boutique Hotel,
1440 px wide (and 360 px for the mobile view). The data is what the dev seed and the E2E runs produced through the
public API (a few walk-ins and check-outs); no demo data was invented — the demo template arrives with task 2.9.

| File | Screen |
|---|---|
| `command-center-light.png`, `command-center-dark.png` | Command Center with a selected room |
| `command-center-light-360.png` | Command Center at 360 px (drawer navigation, compact live status) |
| `room-board-light.png`, `room-board-dark.png` | Room Board with filters and the room panel open |
| `ops-timeline-light.png`, `ops-timeline-dark.png` | Ops Timeline, grouped by day in the property's time zone |

## Rack redesign — "colour = meaning" (2026-12-14)

`command-center-*.png` and `room-board-*.png` were retaken after the rack redesign, from the demo template data
(Aurora Boutique Hotel, 1440 px, property time 23:50). Squinting at them, only the rooms that need someone stand out:
Dirty and Cleaning stripes, the OOO cells (108, 312) and the conflict mark on 108. Clean rooms have a neutral stripe and
muted text; Inspected only a slightly stronger neutral stripe. Every cell has the same height (four fixed lines);
labels are short (Occ, Vac, Dirty, Clng., Clean, Insp.) and never cut; due in/out, VIP and conflict are corner icons,
explained in the legend; the full state is the tooltip and the accessible name. *Requires attention* shows the ETA of a
dirty arrival ("208 — due 15:20, still dirty") and marks it Overdue once that time has passed. axe (light/dark,
1440/360 px): 0 serious. The room panel is closed in these shots; `command-center-light-360.png` and the timeline shots
are from the earlier pass.

## Compared with `../05-command-center-light.png`

Same as the mockup: header with brand, property, business date, time zone, local time and live status; sidebar; KPI
strip (occupancy as `occupied / sellable`, arrivals, departures, OOO, OOS); room rack by floor with the legend and the
four dimensions (neutral occupancy, cleanliness stripe + icon + label, separate OOO/OOS and privacy indicators);
Requires attention; selected room panel ("Room 204 — Occupied"); Housekeeping today; Ops Timeline (today).

Different on purpose:

- **Rack width.** Cells keep the 72 px minimum of the tokens, so at 1440 px the rack takes the full width and
  *Requires attention* moves to the lower row; beside the rack it appears from 1680 px on.
- **No search or notification bell** in the header: neither feature exists yet (they come with their own tasks).
- **Selected room panel** shows type, floor, stay dates, charges, payments and balance. Guest name and rate are not
  shown: the board carries no personal data and the stay API returns no guest name; the folio has no nightly rate.
- **Expected arrivals** counts rooms with an *assigned* arrival today (board flag); arrivals without a room are not
  in the board yet.

Seed realism (reported, not changed): the dev seed starts every room vacant and clean, with no reservations, no OOO/OOS
period and no DND/MUR (privacy arrives with GuestServices, v0.2). The KPI strip, *Requires attention* and the
housekeeping counts therefore show little until data is created — through the UI of later tasks or the demo template
of task 2.9.
