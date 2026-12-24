# PropertySetup Module

Status: In progress (task 1.1 done) · Schema: `property` · Owner docs: `modules.md` row #3 · First release: v0.1

## 1. Purpose
Source of truth for property settings (timezone, currency, check-in/out times, policies), floors, room types, rooms, departments and outlets. It does **not** own room status (four dimensions, ADR-0005) or prices (Reservations).

## 2. Aggregates and key entities
All rows are tenant- and property-scoped (`tenant_id`, `property_id`, forced RLS); every feature works on the property selected in the session and answers 403 `tenant.property_context_missing` without one (e.g. an owner at organisation level).

| Entity | Invariants |
|---|---|
| **PropertySettings** (one per property, key = `property_id`) | IANA time zone; ISO currency, **fixed after the first configuration** (`property.currency_locked`, 422) because rates, folios and payments are stored in it and v1 has no multi-currency (B4); `languages` always contains `defaultLanguage`; `reversalLimit` is `Money` in the property currency (B6). `[Audited]`. |
| **Floor** | Number −5…200, unique per property. Deletable only without rooms (active or inactive). `[Audited]`. |
| **RoomType** | Code 2–10 letters/digits, stored upper case, unique per property; `1 ≤ baseOccupancy ≤ maxOccupancy ≤ 12` (check constraint; R9 uses `maxOccupancy`). Deletable only if **no room ever used it** — its physical inventory was then always 0, so no reservation can depend on it. `[Audited]`. |
| **Room** | Number 1–10 characters, stored upper case, unique per property; floor and room type of the same property; static QR code = 16 random bytes (base64url, 128 bits, never derived from the room), stored **only as `static_qr_code_hash`** (SHA-256, globally unique, `[NotAudited]`; ADR-0022, G2 path b); a new room gets a code nobody knows, staff rotate it to print the card. Never deleted: `DELETE` deactivates (soft delete) — guarded and implemented by FrontDesk since ADR-0021 (M6: refused with a guest in the room or booked into it) —, `PUT` with `isActive: true` reactivates; `PUT` with `isActive: false` on an active room is refused (422 `property.room_deactivate_with_delete`). Only active rooms are physical inventory. `[Audited]`. |

## 3. Features (vertical slices)
| Feature | Type | Endpoint | Permission | Rules | Release | Status |
|---|---|---|---|---|---|---|
| GetPropertySettings | Query | `GET /api/property-settings` | `property.setup.manage` | — | v0.1 | ☑ |
| ConfigurePropertySettings | Command | `PUT /api/property-settings` | `property.setup.manage` | B4, B6 | v0.1 | ☑ |
| ListFloors / CreateFloor / UpdateFloor / DeleteFloor | Query / Commands | `GET, POST /api/floors`, `PUT, DELETE /api/floors/{id}` | `property.setup.manage` | — | v0.1 | ☑ |
| ListRoomTypes / CreateRoomType / UpdateRoomType / DeleteRoomType | Query / Commands | `GET, POST /api/room-types`, `PUT, DELETE /api/room-types/{id}` | `property.setup.manage` | R9 | v0.1 | ☑ |
| RotateRoomQrCode | Command | `POST /api/rooms/{id}/qr-code` → `{ roomId, number, url, qrSvg }` (`/room#c=<code>`, shown once, `no-store`; inactive room 422 `property.room_inactive`) | `property.setup.manage` | G2, ADR-0022 | v0.2 | ☑ (3.1) |
| ListRooms / CreateRoom / UpdateRoom | Query / Commands | `GET, POST /api/rooms` (`?floorId&roomTypeId&includeInactive`), `PUT /api/rooms/{id}` (`DELETE` → FrontDesk, ADR-0021) | `property.setup.manage` | M6 | v0.1 | ☑ |

Reads use `property.setup.manage` too: they serve the Settings screens. Other modules read the structure through `IPropertySetupApi`; front-desk screens get room types from availability search (Reservations) and rooms from the Live Room Board (Insights).

## 4. Contracts exposed (`PropertySetup.Contracts`)
- Ids: `RoomTypeId`, `RoomId`, `FloorId`.
- Queries (`IPropertySetupApi`, runs in the caller's unit of work and tenant): `GetSettingsAsync(propertyId)` → time zone, currency, check-in/out, reversal limit, `InspectionRequired` (task 2.1, Housekeeping), `OosWarningDays` (task 2.7, Maintenance: days after which an open-ended out-of-service period is reported; setting `oosWarningDays`, default 7, additive in `PUT /api/property-settings` and its response — omitted keeps the current value) (+ `LocalDate(utcNow)`); `GetRoomTypesAsync(propertyId)` → room types with `ActiveRoomCount`; `GetRoomsAsync(propertyId)` → rooms with floor, type and `IsActive` (task 1.7). ADR-0021: `LockRoomAsync(propertyId, roomId, exclusive)` — `FOR UPDATE` for a deactivation, `FOR SHARE` for every room assignment (Reservations) — and `DeactivateRoomAsync(propertyId, roomId)`, the one contract write, called only by FrontDesk's guarded deactivation in its unit of work.
- `FindRoomByQrCodeAsync(code)` (task 3.1): the active room of the current property whose code hash matches.
- `IRoomQrCodeLocator.EnterTenantAsync(code)` (task 3.1, ADR-0022): enters the tenant/property of a scanned code before any tenant is known, through the building block's `TenantLocator` (`property.room-qr-code`; `hos_platform` may read only `static_qr_code_hash, tenant_id, property_id`).
- Commands: none.

Sync dependencies: `Platform.Contracts` (modules.md §3). Reservations depends on `PropertySetup.Contracts`.

## 5. Events
- Published (outbox `property.outbox_messages`): `property.room-type-changed` (create, update, delete — `isDeleted`), `property.room-changed` (create, update, deactivate; renumbering a floor publishes it for each of the floor's rooms; `previousRoomTypeId` when the type changed), `property.settings-changed` (`changedKeys`; nothing when nothing changed). See `02-domain/domain-events.md`.
- Consumed: none.

## 6. Realtime
None yet.

## 7. Data
`property.property_settings` (PK `property_id`, `reversal_limit_amount numeric(19,4)` + `reversal_limit_currency char(3)` as an EF complex type), `property.floors` (unique `tenant_id, property_id, number`), `property.room_types` (unique `tenant_id, property_id, code`, check constraint on occupancy), `property.rooms` (unique `tenant_id, property_id, number`; FKs to floor and room type with `RESTRICT`; global unique `static_qr_code` — the guest app resolves it before a tenant is known). Every table has forced RLS (`EnableTenantRowLevelSecurity`) and an EF tenant query filter. Migration: `dotnet ef migrations add <Name> --project src/Modules/PropertySetup/HospitalityOS.Modules.PropertySetup --startup-project src/Modules/PropertySetup/HospitalityOS.Modules.PropertySetup --output-dir Infrastructure/Migrations`.

Seed: `scripts/seed/dev-seed.sql` creates the template hotel **Aurora Boutique Hotel** (Europe/Istanbul, EUR, floors 1–3 with rooms x01–x14; design brief: STD ×16 (101–114, 201–202), SUP ×10 (207–214, 301–302), DLX ×10 (203–206, 303–308), FAM ×4 (309–312), STE ×2 (313–314) = 42; upserts, so older local layouts converge) and settings for **Aurora Bodrum** (no rooms). Seeded rows publish no events.

## 8. Tests
`HospitalityOS.Modules.PropertySetup.Tests` (HTTP with real sessions, Testcontainers):
- Settings: not configured → 404; configure/read; B4 currency lock; only changed keys published; field validation (time zone, currency, amount scale/sign); REC refused (403); owner without property → 403 `tenant.property_context_missing`.
- Structure: create/list with floor and type; duplicate number/code → 409; occupancy validation; delete guards (floor/type in use, also by inactive rooms); deactivate/reactivate; a floor of another property of the same tenant → 404; events in the outbox (`room-type-changed`, `room-changed` incl. type change, deactivation, floor renumbering).
- Dev seed: `dev-seed.sql` loads (twice, idempotent) against the migrated schema; the owner sees 3 floors × 14 rooms, 5 types with 42 active rooms.
- Tenant isolation suite: all 14 endpoints, B's floor/room type/room ids in routes and bodies.

## 9. Open issues / decisions
- Departments and outlets follow with the modules that need them (Housekeeping/Maintenance, Dining).
- `property.settings-changed` and `property.room-type-changed` have no consumer yet except Reservations (task 1.3); Insights follows in 2.5.
