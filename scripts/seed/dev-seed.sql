-- HospitalityOS local development / E2E seed (task 0.12a, hotel structure since task 1.1). NOT for production.
--
-- Tenant "Aurora Hotels" (accent bronze) with two properties:
--   Aurora Boutique Hotel  the template hotel (data-and-persistence.md §7, fictional): Europe/Istanbul, EUR, 3 floors,
--                          42 rooms, 5 room types — STD ×16, SUP ×10, DLX ×10, FAM ×4, STE ×2 (design brief)
--                          rates: BAR + ADV (−10 %) + NRF (−15 %), BAR prices from 45 days back to 730 days ahead (task 1.2)
--                          inventory: the same window per room type (task 1.3)
--   Aurora Bodrum          a second property with settings only (no rooms), for the owner's property picker
--
-- Idempotent (fixed ids, upserts): run it as often as you like with scripts/seed-dev.sh or scripts/seed-dev.ps1.
-- Runs as the application role hos_app with app.tenant_id set, the same path the API uses, so RLS WITH CHECK applies.
--
-- Users (password for both: Aurora-Demo-2026!  — local only, ASP.NET Core Identity V3 hash with a fixed salt):
--   reception@aurora.test  Receptionist (REC) at Aurora Boutique Hotel → lands there directly after login (owner, 2026-12-14)
--   owner@aurora.test      Owner (OW) at organisation level            → picks the organisation or a property
--   frontoffice@aurora.test, hk.supervisor@aurora.test, housekeeper@aurora.test, maintenance@aurora.test
--                          FDM, HKS, HK, MTS at Aurora Boutique Hotel: the staff the demo seed acts as (task 2.9 ahead)
--   technician@aurora.test, manager@aurora.test
--                          TEC, GM at Aurora Boutique Hotel: with REC and HK the roles of the demo role switch (task 2.9)
--
-- Tenant "Harbor City Hotel" (accent harbour blue, task 2.9): the second demo hotel, sibling of every demo sandbox for
-- the Tenant Isolation Playground — one property, Europe/London, GBP, 3 floors × 8 rooms, room types CLS ×14, HBV ×8,
-- LFT ×2, BAR prices, inventory; staff reception@, frontoffice@, hk.supervisor@, housekeeper@, maintenance@,
-- technician@, manager@harbor.test (same password).
--
-- Operational data (bookings, stays, folios, housekeeping, maintenance, night audits) is NOT written here: the API's
-- seed-demo mode creates it through the real endpoints (scripts/seed-dev.sh, the compose service "seed").
\set ON_ERROR_STOP on

BEGIN;

INSERT INTO identity.users (id, email, normalized_email, display_name, locale, status, password_hash,
                            failed_login_count, lockout_ends_at, is_platform_admin, created_at, last_login_at)
VALUES
  ('0193c000-0000-7000-8000-000000000101', 'reception@aurora.test', 'RECEPTION@AURORA.TEST', 'Ada Reception', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8000-000000000102', 'owner@aurora.test', 'OWNER@AURORA.TEST', 'Oğuz Owner', 'tr',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8000-000000000103', 'frontoffice@aurora.test', 'FRONTOFFICE@AURORA.TEST', 'Selin Front Office', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8000-000000000104', 'hk.supervisor@aurora.test', 'HK.SUPERVISOR@AURORA.TEST', 'Derya Housekeeping', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8000-000000000105', 'housekeeper@aurora.test', 'HOUSEKEEPER@AURORA.TEST', 'Mert Housekeeper', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8000-000000000106', 'maintenance@aurora.test', 'MAINTENANCE@AURORA.TEST', 'Kerem Maintenance', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8000-000000000107', 'technician@aurora.test', 'TECHNICIAN@AURORA.TEST', 'Emre Technician', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8000-000000000108', 'manager@aurora.test', 'MANAGER@AURORA.TEST', 'Leyla Manager', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8002-000000000101', 'reception@harbor.test', 'RECEPTION@HARBOR.TEST', 'Grace Reception', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8002-000000000102', 'frontoffice@harbor.test', 'FRONTOFFICE@HARBOR.TEST', 'Oliver Front Office', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8002-000000000103', 'hk.supervisor@harbor.test', 'HK.SUPERVISOR@HARBOR.TEST', 'Ruth Housekeeping', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8002-000000000104', 'housekeeper@harbor.test', 'HOUSEKEEPER@HARBOR.TEST', 'Sam Housekeeper', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8002-000000000105', 'maintenance@harbor.test', 'MAINTENANCE@HARBOR.TEST', 'Ian Maintenance', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8002-000000000106', 'technician@harbor.test', 'TECHNICIAN@HARBOR.TEST', 'Dev Technician', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8002-000000000107', 'manager@harbor.test', 'MANAGER@HARBOR.TEST', 'Alice Manager', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL)
ON CONFLICT (id) DO UPDATE
  SET password_hash = EXCLUDED.password_hash, status = 'Active', failed_login_count = 0, lockout_ends_at = NULL;

SET LOCAL app.tenant_id = '0193c000-0000-7000-8000-000000000001';

INSERT INTO platform.tenants (id, name, status, is_demo, created_at, accent_light, accent_dark)
VALUES ('0193c000-0000-7000-8000-000000000001', 'Aurora Hotels', 'Active', false, now(), '#8A4B2A', '#E0A97E')
ON CONFLICT (id) DO UPDATE SET accent_light = EXCLUDED.accent_light, accent_dark = EXCLUDED.accent_dark;

INSERT INTO platform.properties (id, tenant_id, name, status, created_at)
VALUES
  ('0193c000-0000-7000-8000-000000000011', '0193c000-0000-7000-8000-000000000001', 'Aurora Boutique Hotel', 'Active', now()),
  ('0193c000-0000-7000-8000-000000000012', '0193c000-0000-7000-8000-000000000001', 'Aurora Bodrum', 'Active', now())
ON CONFLICT (id) DO UPDATE SET name = EXCLUDED.name;

INSERT INTO identity.memberships (id, tenant_id, user_id, status, created_at)
VALUES
  ('0193c000-0000-7000-8000-000000000201', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000101', 'Active', now()),
  ('0193c000-0000-7000-8000-000000000202', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000102', 'Active', now()),
  ('0193c000-0000-7000-8000-000000000203', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000103', 'Active', now()),
  ('0193c000-0000-7000-8000-000000000204', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000104', 'Active', now()),
  ('0193c000-0000-7000-8000-000000000205', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000105', 'Active', now()),
  ('0193c000-0000-7000-8000-000000000206', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000106', 'Active', now()),
  ('0193c000-0000-7000-8000-000000000207', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000107', 'Active', now()),
  ('0193c000-0000-7000-8000-000000000208', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000108', 'Active', now())
ON CONFLICT (id) DO NOTHING;

INSERT INTO identity.role_assignments (id, tenant_id, user_id, role_code, scope_type, scope_id, created_at)
VALUES
  ('0193c000-0000-7000-8000-000000000301', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000101',
   'REC', 'Property', '0193c000-0000-7000-8000-000000000011', now()),
  ('0193c000-0000-7000-8000-000000000303', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000102',
   'OW', 'Organization', '0193c000-0000-7000-8000-000000000001', now()),
  ('0193c000-0000-7000-8000-000000000304', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000103',
   'FDM', 'Property', '0193c000-0000-7000-8000-000000000011', now()),
  ('0193c000-0000-7000-8000-000000000305', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000104',
   'HKS', 'Property', '0193c000-0000-7000-8000-000000000011', now()),
  ('0193c000-0000-7000-8000-000000000306', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000105',
   'HK', 'Property', '0193c000-0000-7000-8000-000000000011', now()),
  ('0193c000-0000-7000-8000-000000000307', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000106',
   'MTS', 'Property', '0193c000-0000-7000-8000-000000000011', now()),
  ('0193c000-0000-7000-8000-000000000308', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000107',
   'TEC', 'Property', '0193c000-0000-7000-8000-000000000011', now()),
  ('0193c000-0000-7000-8000-000000000309', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000108',
   'GM', 'Property', '0193c000-0000-7000-8000-000000000011', now())
ON CONFLICT (id) DO NOTHING;

-- Until 2026-12-14 the receptionist also worked at Aurora Bodrum; removed so the default hotel is the template hotel.
DELETE FROM identity.role_assignments WHERE id = '0193c000-0000-7000-8000-000000000302';

-- ---------------------------------------------------------------------------------------------------------------------
-- PropertySetup (task 1.1): settings of both properties; floors, room types and rooms of Aurora Boutique Hotel.
-- Seeded rows publish no events; the Reservations inventory of these room types is seeded below (task 1.3).
-- ---------------------------------------------------------------------------------------------------------------------
INSERT INTO property.property_settings (property_id, tenant_id, time_zone_id, currency, check_in_time, check_out_time,
                                        default_language, languages, inspection_required, room_charge_allowed,
                                        created_at, updated_at, reversal_limit_amount, reversal_limit_currency)
VALUES
  ('0193c000-0000-7000-8000-000000000011', '0193c000-0000-7000-8000-000000000001', 'Europe/Istanbul', 'EUR', '14:00', '12:00',
   'en', ARRAY['en', 'tr', 'de', 'ru', 'ar'], true, true, now(), now(), 250, 'EUR'),
  ('0193c000-0000-7000-8000-000000000012', '0193c000-0000-7000-8000-000000000001', 'Europe/Istanbul', 'EUR', '14:00', '11:00',
   'tr', ARRAY['tr', 'en'], false, true, now(), now(), 150, 'EUR')
ON CONFLICT (property_id) DO NOTHING;

INSERT INTO property.floors (id, tenant_id, property_id, number, name, created_at, updated_at)
SELECT ('0193c000-0000-7000-8000-00000000040' || f)::uuid, '0193c000-0000-7000-8000-000000000001',
       '0193c000-0000-7000-8000-000000000011', f, name, now(), now()
FROM (VALUES (1, 'First floor'), (2, 'Second floor'), (3, 'Third floor')) AS floors(f, name)
ON CONFLICT (id) DO NOTHING;

-- Room types of the design brief (2026-12-13): STD ×16, SUP ×10, DLX ×10, FAM ×4, STE ×2 = 42. Upserts, so a database
-- seeded with an earlier layout converges (id …502 was TWN before).
INSERT INTO property.room_types (id, tenant_id, property_id, code, name, base_occupancy, max_occupancy, description,
                                 amenities, created_at, updated_at)
VALUES
  ('0193c000-0000-7000-8000-000000000501', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011',
   'STD', 'Standard Double', 2, 2, 'Queen bed, city view, 20 m².', ARRAY['Wi-Fi', 'Air conditioning', 'Safe'], now(), now()),
  ('0193c000-0000-7000-8000-000000000502', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011',
   'SUP', 'Superior', 2, 2, 'Queen bed, larger room with seating corner, 24 m².', ARRAY['Wi-Fi', 'Air conditioning', 'Safe', 'Minibar'], now(), now()),
  ('0193c000-0000-7000-8000-000000000503', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011',
   'DLX', 'Deluxe', 2, 3, 'King bed, Bosphorus glimpse, 28 m², sofa bed.', ARRAY['Wi-Fi', 'Air conditioning', 'Safe', 'Minibar', 'Bathtub'], now(), now()),
  ('0193c000-0000-7000-8000-000000000504', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011',
   'FAM', 'Family', 2, 4, 'Double bed and bunk beds, 32 m².', ARRAY['Wi-Fi', 'Air conditioning', 'Safe', 'Minibar'], now(), now()),
  ('0193c000-0000-7000-8000-000000000505', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011',
   'STE', 'Suite', 2, 3, 'Separate living area, terrace, 45 m².', ARRAY['Wi-Fi', 'Air conditioning', 'Safe', 'Minibar', 'Bathtub', 'Terrace', 'Espresso machine'], now(), now())
ON CONFLICT (id) DO UPDATE
  SET code = EXCLUDED.code, name = EXCLUDED.name, base_occupancy = EXCLUDED.base_occupancy,
      max_occupancy = EXCLUDED.max_occupancy, description = EXCLUDED.description, amenities = EXCLUDED.amenities,
      updated_at = now();

-- 42 rooms, 14 per floor (x01–x14). Id = …-8001-<room number>. The static QR code is stored only as the SHA-256 of a
-- random secret (ADR-0022): here the hash of random bytes nobody knows — staff rotate a room's code to print its card.
-- Layout of the design brief: 204 is a Deluxe, 207 a Superior; 305 and 307 (flow F-3) are both Deluxe.
INSERT INTO property.rooms (id, tenant_id, property_id, number, floor_id, room_type_id, features, static_qr_code_hash, is_active,
                            created_at, updated_at)
SELECT ('0193c000-0000-7000-8001-' || lpad(number::text, 12, '0'))::uuid,
       '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011',
       number::text,
       ('0193c000-0000-7000-8000-00000000040' || number / 100)::uuid,
       ('0193c000-0000-7000-8000-00000000050' || type_no)::uuid,
       features, sha256(uuid_send(gen_random_uuid()) || uuid_send(gen_random_uuid())), true, now(), now()
FROM (
  SELECT number,
         CASE
           WHEN number BETWEEN 101 AND 114 OR number BETWEEN 201 AND 202 THEN 1   -- STD ×16
           WHEN number BETWEEN 207 AND 214 OR number BETWEEN 301 AND 302 THEN 2   -- SUP ×10
           WHEN number BETWEEN 203 AND 206 OR number BETWEEN 303 AND 308 THEN 3   -- DLX ×10
           WHEN number BETWEEN 309 AND 312 THEN 4                                 -- FAM ×4
           ELSE 5                                                                 -- STE ×2 (313–314)
         END AS type_no,
         CASE WHEN number % 100 IN (1, 14) THEN ARRAY['Corner room'] ELSE ARRAY[]::text[] END AS features
  FROM (SELECT f * 100 + r AS number FROM generate_series(1, 3) AS f, generate_series(1, 14) AS r) AS numbers
) AS rooms
ON CONFLICT (id) DO UPDATE SET room_type_id = EXCLUDED.room_type_id, features = EXCLUDED.features, is_active = true, updated_at = now();

-- ---------------------------------------------------------------------------------------------------------------------
-- Reservations rates (task 1.2): 3 cancellation policies, 3 rate plans — BAR (base) and two derived plans — and BAR
-- prices per room type from 45 days before the hotel's current date (the demo seed's history) to 730 days ahead — flat per room type (design brief: DLX EUR 142 per
-- night). Re-running resets the template prices.
-- ---------------------------------------------------------------------------------------------------------------------
INSERT INTO reservations.cancellation_policies (id, tenant_id, property_id, code, name, free_until_hours_before_arrival,
                                                penalty_type, penalty_value, created_at, updated_at)
VALUES
  ('0193c000-0000-7000-8000-000000000601', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011',
   'FLEX', 'Flexible: free until 48 h before arrival, then first night', 48, 'FirstNight', 0, now(), now()),
  ('0193c000-0000-7000-8000-000000000602', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011',
   'ADV', 'Advance: free until 7 days before arrival, then 50 %', 168, 'Percent', 50, now(), now()),
  ('0193c000-0000-7000-8000-000000000603', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011',
   'NRF', 'Non-refundable', 0, 'Percent', 100, now(), now())
ON CONFLICT (id) DO NOTHING;

INSERT INTO reservations.rate_plans (id, tenant_id, property_id, code, name, meal_plan, cancellation_policy_id, is_derived,
                                     parent_rate_plan_id, derivation, derivation_value, is_active, created_at, updated_at)
VALUES
  ('0193c000-0000-7000-8000-000000000701', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011',
   'BAR', 'Best available rate', 'RoomOnly', '0193c000-0000-7000-8000-000000000601', false, NULL, NULL, NULL, true, now(), now()),
  ('0193c000-0000-7000-8000-000000000702', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011',
   'ADV', 'Advance purchase', 'RoomOnly', '0193c000-0000-7000-8000-000000000602', true,
   '0193c000-0000-7000-8000-000000000701', 'PercentOff', 10, true, now(), now()),
  ('0193c000-0000-7000-8000-000000000703', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011',
   'NRF', 'Non-refundable', 'RoomOnly', '0193c000-0000-7000-8000-000000000603', true,
   '0193c000-0000-7000-8000-000000000701', 'PercentOff', 15, true, now(), now())
ON CONFLICT (id) DO NOTHING;

INSERT INTO reservations.daily_rates (tenant_id, rate_plan_id, room_type_id, date, property_id, amount, currency)
SELECT '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000701', types.id, day::date,
       '0193c000-0000-7000-8000-000000000011',
       types.price, 'EUR'
FROM (VALUES ('0193c000-0000-7000-8000-000000000501'::uuid, 110.00),   -- STD
             ('0193c000-0000-7000-8000-000000000502'::uuid, 125.00),   -- SUP
             ('0193c000-0000-7000-8000-000000000503'::uuid, 142.00),   -- DLX
             ('0193c000-0000-7000-8000-000000000504'::uuid, 180.00),   -- FAM
             ('0193c000-0000-7000-8000-000000000505'::uuid, 260.00))   -- STE
     AS types(id, price),
     generate_series((now() AT TIME ZONE 'Europe/Istanbul')::date - 45,
                     (now() AT TIME ZONE 'Europe/Istanbul')::date + 729, interval '1 day') AS day
ON CONFLICT (tenant_id, rate_plan_id, room_type_id, date) DO UPDATE SET amount = EXCLUDED.amount, currency = EXCLUDED.currency;

-- ---------------------------------------------------------------------------------------------------------------------
-- Reservations inventory (task 1.3): from 45 days before to 730 nights after the hotel's current date per room type, physical count = active
-- rooms (recounted on every run, so a changed layout converges). The API's daily job extends the horizon afterwards.
-- ---------------------------------------------------------------------------------------------------------------------
INSERT INTO reservations.room_type_inventory (tenant_id, room_type_id, date, property_id, physical_count, out_of_order,
                                              sold, blocked, overbooking_limit)
SELECT '0193c000-0000-7000-8000-000000000001', types.id, day::date, '0193c000-0000-7000-8000-000000000011',
       (SELECT count(*) FROM property.rooms r WHERE r.room_type_id = types.id AND r.is_active), 0, 0, 0, 0
FROM property.room_types types,
     generate_series((now() AT TIME ZONE 'Europe/Istanbul')::date - 45,
                     (now() AT TIME ZONE 'Europe/Istanbul')::date + 729, interval '1 day') AS day
WHERE types.property_id = '0193c000-0000-7000-8000-000000000011'
ON CONFLICT (tenant_id, room_type_id, date) DO UPDATE SET physical_count = EXCLUDED.physical_count;

-- ---------------------------------------------------------------------------------------------------------------------
-- Housekeeping (task 2.1): every room of the template hotel starts Clean (owner, 2026-12-13). Rooms that already have a
-- state keep it, so re-running does not reset the work of a session.
-- ---------------------------------------------------------------------------------------------------------------------
INSERT INTO housekeeping.room_cleanliness (tenant_id, room_id, property_id, state, updated_at, updated_by)
SELECT r.tenant_id, r.id, r.property_id, 'Clean', now(), NULL
FROM property.rooms r
WHERE r.property_id = '0193c000-0000-7000-8000-000000000011'
ON CONFLICT (tenant_id, room_id) DO NOTHING;

-- ---------------------------------------------------------------------------------------------------------------------
-- Insights Live Room Board (task 2.5): the read model the structure events would have built (rooms are seeded as SQL,
-- so no property.room-changed was ever published). Rooms start vacant and Clean, like the Housekeeping rows above;
-- dimensions already reported by a session are kept.
-- ---------------------------------------------------------------------------------------------------------------------
INSERT INTO insights.properties (tenant_id, property_id, time_zone_id)
SELECT s.tenant_id, s.property_id, s.time_zone_id FROM property.property_settings s
WHERE s.tenant_id = '0193c000-0000-7000-8000-000000000001'
ON CONFLICT (tenant_id, property_id) DO UPDATE SET time_zone_id = EXCLUDED.time_zone_id;

INSERT INTO insights.board_room_types (tenant_id, room_type_id, property_id, code)
SELECT t.tenant_id, t.id, t.property_id, t.code FROM property.room_types t
WHERE t.property_id = '0193c000-0000-7000-8000-000000000011'
ON CONFLICT (tenant_id, room_type_id) DO UPDATE SET code = EXCLUDED.code;

INSERT INTO insights.board_rooms (tenant_id, room_id, property_id, number, floor, room_type_id, is_active, occupancy, stay_id,
                                  cleanliness, sequence, updated_at)
SELECT r.tenant_id, r.id, r.property_id, r.number, f.number, r.room_type_id, r.is_active, 'Vacant', NULL, 'Clean', 0, now()
FROM property.rooms r JOIN property.floors f ON f.id = r.floor_id
WHERE r.property_id = '0193c000-0000-7000-8000-000000000011'
ON CONFLICT (tenant_id, room_id) DO UPDATE SET number = EXCLUDED.number, floor = EXCLUDED.floor,
    room_type_id = EXCLUDED.room_type_id, is_active = EXCLUDED.is_active;

-- =====================================================================================================================
-- Harbor City Hotel (task 2.9): the second demo hotel, its own tenant. Same structure as above, smaller; the demo seed
-- plays a week of history for it through the API.
-- =====================================================================================================================
SET LOCAL app.tenant_id = '0193c000-0000-7000-8002-000000000001';

INSERT INTO platform.tenants (id, name, status, is_demo, created_at, accent_light, accent_dark)
VALUES ('0193c000-0000-7000-8002-000000000001', 'Harbor City Hotel', 'Active', false, now(), '#24577F', '#8EC1E8')
ON CONFLICT (id) DO UPDATE SET accent_light = EXCLUDED.accent_light, accent_dark = EXCLUDED.accent_dark;

INSERT INTO platform.properties (id, tenant_id, name, status, created_at)
VALUES ('0193c000-0000-7000-8002-000000000011', '0193c000-0000-7000-8002-000000000001', 'Harbor City Hotel', 'Active', now())
ON CONFLICT (id) DO UPDATE SET name = EXCLUDED.name;

INSERT INTO identity.memberships (id, tenant_id, user_id, status, created_at)
VALUES
  ('0193c000-0000-7000-8002-000000000201', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000101', 'Active', now()),
  ('0193c000-0000-7000-8002-000000000202', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000102', 'Active', now()),
  ('0193c000-0000-7000-8002-000000000203', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000103', 'Active', now()),
  ('0193c000-0000-7000-8002-000000000204', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000104', 'Active', now()),
  ('0193c000-0000-7000-8002-000000000205', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000105', 'Active', now()),
  ('0193c000-0000-7000-8002-000000000206', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000106', 'Active', now()),
  ('0193c000-0000-7000-8002-000000000207', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000107', 'Active', now())
ON CONFLICT (id) DO NOTHING;

INSERT INTO identity.role_assignments (id, tenant_id, user_id, role_code, scope_type, scope_id, created_at)
VALUES
  ('0193c000-0000-7000-8002-000000000301', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000101',
   'REC', 'Property', '0193c000-0000-7000-8002-000000000011', now()),
  ('0193c000-0000-7000-8002-000000000302', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000102',
   'FDM', 'Property', '0193c000-0000-7000-8002-000000000011', now()),
  ('0193c000-0000-7000-8002-000000000303', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000103',
   'HKS', 'Property', '0193c000-0000-7000-8002-000000000011', now()),
  ('0193c000-0000-7000-8002-000000000304', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000104',
   'HK', 'Property', '0193c000-0000-7000-8002-000000000011', now()),
  ('0193c000-0000-7000-8002-000000000305', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000105',
   'MTS', 'Property', '0193c000-0000-7000-8002-000000000011', now()),
  ('0193c000-0000-7000-8002-000000000306', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000106',
   'TEC', 'Property', '0193c000-0000-7000-8002-000000000011', now()),
  ('0193c000-0000-7000-8002-000000000307', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000107',
   'GM', 'Property', '0193c000-0000-7000-8002-000000000011', now())
ON CONFLICT (id) DO NOTHING;

INSERT INTO property.property_settings (property_id, tenant_id, time_zone_id, currency, check_in_time, check_out_time,
                                        default_language, languages, inspection_required, room_charge_allowed,
                                        created_at, updated_at, reversal_limit_amount, reversal_limit_currency)
VALUES ('0193c000-0000-7000-8002-000000000011', '0193c000-0000-7000-8002-000000000001', 'Europe/London', 'GBP', '15:00', '11:00', 'en', ARRAY['en', 'de'], true, true, now(), now(), 200, 'GBP')
ON CONFLICT (property_id) DO NOTHING;

INSERT INTO property.floors (id, tenant_id, property_id, number, name, created_at, updated_at)
SELECT ('0193c000-0000-7000-8002-00000000040' || f)::uuid, '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', f, name, now(), now()
FROM (VALUES (1, 'Quay level'), (2, 'Second floor'), (3, 'Top floor')) AS floors(f, name)
ON CONFLICT (id) DO NOTHING;

INSERT INTO property.room_types (id, tenant_id, property_id, code, name, base_occupancy, max_occupancy, description,
                                 amenities, created_at, updated_at)
VALUES
  ('0193c000-0000-7000-8002-000000000501', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', 'CLS', 'Classic Double', 2, 2, 'Double bed, courtyard side, 18 m².', ARRAY['Wi-Fi', 'Tea and coffee', 'Safe'], now(), now()),
  ('0193c000-0000-7000-8002-000000000502', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', 'HBV', 'Harbour View', 2, 3, 'King bed, floor-to-ceiling window over the harbour, 24 m².', ARRAY['Wi-Fi', 'Tea and coffee', 'Safe', 'Minibar'], now(), now()),
  ('0193c000-0000-7000-8002-000000000503', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', 'LFT', 'Loft Suite', 2, 4, 'Two levels, sofa bed, harbour view, 40 m².', ARRAY['Wi-Fi', 'Tea and coffee', 'Safe', 'Minibar', 'Bathtub'], now(), now())
ON CONFLICT (id) DO NOTHING;

-- 24 rooms, 8 per floor (x01–x08). Id = …-8003-<room number>. Classic x01–x05 (and 301–304), Harbour View 106–108,
-- 206–208, 305–306, Lofts 307–308.
INSERT INTO property.rooms (id, tenant_id, property_id, number, floor_id, room_type_id, features, static_qr_code_hash, is_active,
                            created_at, updated_at)
SELECT ('0193c000-0000-7000-8003-' || lpad(number::text, 12, '0'))::uuid, '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', number::text,
       ('0193c000-0000-7000-8002-00000000040' || number / 100)::uuid,
       ('0193c000-0000-7000-8002-00000000050' || type_no)::uuid,
       ARRAY[]::text[], sha256(uuid_send(gen_random_uuid()) || uuid_send(gen_random_uuid())), true, now(), now()
FROM (
  SELECT number,
         CASE
           WHEN number % 100 BETWEEN 1 AND 5 AND number < 300 OR number BETWEEN 301 AND 304 THEN 1  -- CLS ×14
           WHEN number BETWEEN 307 AND 308 THEN 3                                                   -- LFT ×2
           ELSE 2                                                                                   -- HBV ×8
         END AS type_no
  FROM (SELECT f * 100 + r AS number FROM generate_series(1, 3) AS f, generate_series(1, 8) AS r) AS numbers
) AS rooms
ON CONFLICT (id) DO NOTHING;

INSERT INTO reservations.cancellation_policies (id, tenant_id, property_id, code, name, free_until_hours_before_arrival,
                                                penalty_type, penalty_value, created_at, updated_at)
VALUES ('0193c000-0000-7000-8002-000000000601', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', 'FLEX', 'Flexible: free until 24 h before arrival, then first night', 24, 'FirstNight', 0, now(), now())
ON CONFLICT (id) DO NOTHING;

INSERT INTO reservations.rate_plans (id, tenant_id, property_id, code, name, meal_plan, cancellation_policy_id, is_derived,
                                     parent_rate_plan_id, derivation, derivation_value, is_active, created_at, updated_at)
VALUES ('0193c000-0000-7000-8002-000000000701', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', 'BAR', 'Best available rate', 'RoomOnly', '0193c000-0000-7000-8002-000000000601', false, NULL, NULL, NULL, true, now(), now())
ON CONFLICT (id) DO NOTHING;

INSERT INTO reservations.daily_rates (tenant_id, rate_plan_id, room_type_id, date, property_id, amount, currency)
SELECT '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000701', types.id, day::date, '0193c000-0000-7000-8002-000000000011', types.price, 'GBP'
FROM (VALUES ('0193c000-0000-7000-8002-000000000501'::uuid, 95.00), ('0193c000-0000-7000-8002-000000000502'::uuid, 135.00), ('0193c000-0000-7000-8002-000000000503'::uuid, 210.00)) AS types(id, price),
     generate_series((now() AT TIME ZONE 'Europe/London')::date - 45,
                     (now() AT TIME ZONE 'Europe/London')::date + 729, interval '1 day') AS day
ON CONFLICT (tenant_id, rate_plan_id, room_type_id, date) DO UPDATE SET amount = EXCLUDED.amount, currency = EXCLUDED.currency;

INSERT INTO reservations.room_type_inventory (tenant_id, room_type_id, date, property_id, physical_count, out_of_order,
                                              sold, blocked, overbooking_limit)
SELECT '0193c000-0000-7000-8002-000000000001', types.id, day::date, '0193c000-0000-7000-8002-000000000011',
       (SELECT count(*) FROM property.rooms r WHERE r.room_type_id = types.id AND r.is_active), 0, 0, 0, 0
FROM property.room_types types,
     generate_series((now() AT TIME ZONE 'Europe/London')::date - 45,
                     (now() AT TIME ZONE 'Europe/London')::date + 729, interval '1 day') AS day
WHERE types.property_id = '0193c000-0000-7000-8002-000000000011'
ON CONFLICT (tenant_id, room_type_id, date) DO UPDATE SET physical_count = EXCLUDED.physical_count;

INSERT INTO housekeeping.room_cleanliness (tenant_id, room_id, property_id, state, updated_at, updated_by)
SELECT r.tenant_id, r.id, r.property_id, 'Clean', now(), NULL
FROM property.rooms r WHERE r.property_id = '0193c000-0000-7000-8002-000000000011'
ON CONFLICT (tenant_id, room_id) DO NOTHING;

INSERT INTO insights.properties (tenant_id, property_id, time_zone_id)
SELECT s.tenant_id, s.property_id, s.time_zone_id FROM property.property_settings s WHERE s.tenant_id = '0193c000-0000-7000-8002-000000000001'
ON CONFLICT (tenant_id, property_id) DO UPDATE SET time_zone_id = EXCLUDED.time_zone_id;

INSERT INTO insights.board_room_types (tenant_id, room_type_id, property_id, code)
SELECT t.tenant_id, t.id, t.property_id, t.code FROM property.room_types t WHERE t.property_id = '0193c000-0000-7000-8002-000000000011'
ON CONFLICT (tenant_id, room_type_id) DO UPDATE SET code = EXCLUDED.code;

INSERT INTO insights.board_rooms (tenant_id, room_id, property_id, number, floor, room_type_id, is_active, occupancy, stay_id,
                                  cleanliness, sequence, updated_at)
SELECT r.tenant_id, r.id, r.property_id, r.number, f.number, r.room_type_id, r.is_active, 'Vacant', NULL, 'Clean', 0, now()
FROM property.rooms r JOIN property.floors f ON f.id = r.floor_id
WHERE r.property_id = '0193c000-0000-7000-8002-000000000011'
ON CONFLICT (tenant_id, room_id) DO NOTHING;

COMMIT;
