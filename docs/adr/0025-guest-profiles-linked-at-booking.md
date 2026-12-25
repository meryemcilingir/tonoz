# 0025. Guest profiles are linked in the booking transaction; department views and opt-in consents

- Status: Accepted
- Date: 2026-12-24

## Context
Task 3.7 starts the Guests module: profiles, preferences, consents, stay history, department-limited views (matrix
note 7) and erasure. The booker's personal data lived only in Reservations, and the integration events carry no names
on purpose ("guestId null until Guests links profiles"). Profiles need that data at the moment of booking; hotels also
know that one e-mail does not mean one person (travel agents, company assistants and OTA relay addresses book many
guests with one address).

## Decision (owner, 2026-12-24)
1. **Linked at booking, in one transaction.** `ReservationBooking` (reservations and walk-ins) calls
   `IGuestsApi.LinkBookerAsync` in its own unit of work — a contract method that writes, enlisting in the caller's
   connection and transaction like the ADR-0016 operations. New synchronous edge **Reservations → Guests**; Guests
   depends only on Identity (the caller's roles), so no cycle. The reservation keeps `booker_guest_id`, and
   `reservation-created` carries `GuestId` (additive field, already in v1).
2. **Matching.** An existing profile is reused only when the normalised e-mail **and** the normalised last name match.
   Otherwise a new profile is created; when only the e-mail matches it is flagged `PossibleDuplicateOf` for a manual
   merge (later). No e-mail: always a new profile.
3. **Department views** (matrix note 7), in one place (`GuestDataAudience`): OW, GM, FDM, REC see the whole profile
   (contact, consents, history); HKS and HK see name, language, VIP level and housekeeping preferences (pillow, room
   location, **room-tagged** allergies such as feathers, fragrance, cleaning products, latex, and housekeeping notes);
   FBM and SRV see **food-tagged** allergies, dietary needs and F&B notes. Every allergy is tagged Food or Room. The
   server leaves out what a department may not see. KIT has no `guests.view` (allergies reach the kitchen with orders,
   task 3.4). Writing preferences and consents is the front office's (`reservations.modify`); erasure `guests.erase`.
4. **Consents are opt-in and append-only.** Marketing, ProfileStorage, AiProcessing: no entry means not given; the
   latest entry wins; each entry keeps its source (Staff with the user, or Guest from the guest app) and time. The guest
   manages them in the guest app (`guest.consents.manage`). **AiProcessing gates AI**: without it, translation (3.6)
   and the concierge never send that guest's texts to an AI provider (`IGuestsApi.AllowsAiProcessingAsync`).
5. **Erasure** (`POST /api/guests/{id}/erasure`): the profile is anonymised; preferences, consents, stay history and
   reservation links are deleted; `guests.guest-data-erased` makes Reservations anonymise the booker snapshot of every
   reservation of the guest.
6. **Stay history** is built from events (`reservation-created`, `-cancelled`, `stay-checked-in`, `-checked-out`) for
   reservations linked to the guest; older reservations without a link add nothing.

## Consequences
- + Every new reservation names its guest from the first event on; the desk can open the profile from the booking.
- + Housekeeping and F&B get what they need without contact or medical data that is not theirs; one class decides it.
- − A new exception to "synchronous calls are queries": booking writes Guests in its transaction (rollback together).
- − Duplicates by design when only the e-mail matches; merging is a later task.
- − Profiles start with 3.7: reservations booked before have none (the demo seed's are linked when they are booked).

## Alternatives considered
- **Guests reads the booker after the event** (Guests → Reservations query): the guest id arrives seconds later and the
  event never carries it.
- **Move the booker master data to Guests**: the cleanest model, but a migration of reservations, wizard and tests.
- **Match by e-mail alone**: merges different people who share an agency or relay address.
