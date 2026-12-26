# Guests Module

Status: In progress (task 3.7) · Schema: `guests` · Owner docs: `modules.md` row #7 · First release: v0.2

## 1. Purpose
Source of truth for guest profiles, their preferences, consents and stay history, and for erasing a guest's personal
data (GDPR). Not: the booker snapshot of a reservation (Reservations keeps it, anonymised on erasure), ID documents
(adapter, later), profile merging (later).

## 2. Aggregates and key entities
| Entity | Notes |
|---|---|
| `GuestProfile` | Names, e-mail, phone, language, VIP level; normalised e-mail and last name for matching; `PossibleDuplicateOf` when another profile has the same e-mail but another last name; `ErasedAt`. |
| `GuestReservation` | Which reservation belongs to which guest (written in the booking transaction, ADR-0025). |
| `StayHistoryEntry` | Booked, Cancelled, CheckedIn, CheckedOut per reservation/stay (from events). |
| `GuestPreference` | Category Pillow, RoomLocation, Allergy (tagged **Food** or **Room**, check constraint), Dietary, Note (with a department); source Staff/Guest, who, when. A food allergy carries an **allergen** (task 3.4, ADR-0027): one of the 14 EU codes or `Other` (default) — always with its text. |
| `GuestConsent` | Marketing, ProfileStorage, AiProcessing; append-only; the latest wins — highest `sequence` (`bigint GENERATED ALWAYS AS IDENTITY`, never the timestamp, owner 2026-12-26); none = not given (opt-in). The full view carries `consentHistory`, newest first in sequence order. |

Rules GU1–GU5 (business-rules.md); department views: `GuestDataAudience` (one place).

## 3. Features (vertical slices)
| Feature | Type | Endpoint | Permission | Rules | Release | Status |
|---|---|---|---|---|---|---|
| `LinkBooker` | Contract method (in Reservations' booking transaction) | — | — | GU1 | v0.2 | Done (3.7) |
| `SearchGuests` | Query | `GET /api/guests?search=` | `guests.view` (e-mail search front office only) | GU2 | v0.2 | Done (3.7) |
| `GetGuest` / `GetReservationGuest` | Query | `GET /api/guests/{id}`, `GET /api/guests/by-reservation/{reservationId}` | `guests.view`, view per department | GU2 | v0.2 | Done (3.7) |
| `AddPreference` / `RemovePreference` | Command | `POST /api/guests/{id}/preferences`, `DELETE …/preferences/{preferenceId}` | `reservations.modify` | GU3 | v0.2 | Done (3.7) |
| `RecordConsent` | Command | `POST /api/guests/{id}/consents` `{ type, granted }` | `reservations.modify` | GU4 | v0.2 | Done (3.7) |
| `GetMyConsents` / `SetMyConsent` | Query/command (guest) | `GET`/`PUT /api/guest/consents` | `guest.consents.manage` | GU4 | v0.2 | Done (3.7) |
| `EraseGuest` | Command | `POST /api/guests/{id}/erasure` | `guests.erase` | GU5 | v0.2 | Done (3.7) |

A body is checked after the guest was found (another tenant's id answers 404 whatever the body).

## 4. Contracts exposed (`Guests.Contracts`)
- `IGuestsApi.GetFoodNeedsAsync(reservationId)` (task 3.4): food-tagged allergies (allergen code or `Other`, full text, a hint code recognised from the text of an uncoded record) and dietary needs of the reservation's guest, for Dining's order snapshot and the guest menu's warning. Health data: never logged.
- `IGuestsApi.LinkBookerAsync(BookerDetails)` — writes in the caller's transaction (ADR-0025, Reservations only).
- `IGuestsApi.AllowsAiProcessingAsync(stayId)` — the stay's guest gave AiProcessing (latest decision); translation
  (3.6) and the concierge must check it before sending a guest's text to an AI provider.

## 5. Events
- Published: `guests.guest-data-erased` (guestId, reservationIds) → Reservations anonymises the booker snapshots.
- Consumed: `reservation-created` → Booked; `reservation-cancelled` → Cancelled; `stay-checked-in` → CheckedIn (with
  the stay, which the guest app's consents use); `stay-checked-out` → CheckedOut.

## 6. Realtime
None.

## 7. Data
`guests.profiles`, `reservations` (PK tenant + reservation), `stay_history`, `preferences`, `consents` — all forced RLS;
outbox and inbox. Migration `InitialGuests`.

## 8. Tests
`GuestTests` (Testcontainers): e-mail AND surname linking with the duplicate flag; **housekeeping cannot read food
allergies, contact data or consents** (HK and HKS), F&B sees only food allergies, dietary needs and F&B notes, KIT 403,
e-mail search front office only, HK cannot write; allergies must be tagged; opt-in consents, latest wins with source,
the guest app's consents; stay history; erasure across profile, consents, history and booker snapshot; another tenant's
guest is 404. Tenant isolation suite (B's guest and preference seeded).

## 9. Open issues / decisions
- Profile merge for flagged duplicates (later).
- Reservations booked before 3.7 have no profile.
- 3.6 must call `AllowsAiProcessingAsync` and test that a guest without the consent never reaches the AI provider.
