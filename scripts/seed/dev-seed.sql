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
--   kitchen@aurora.test, runner@aurora.test, fb.manager@aurora.test
--                          KIT, SRV, FBM at Aurora Boutique Hotel: the kitchen display, the runner list, room service (task 3.4)
--
-- Tenant "Harbor City Hotel" (accent harbour blue, task 2.9): the second demo hotel, sibling of every demo sandbox for
-- the Tenant Isolation Playground — one property, Europe/London, GBP, 3 floors × 8 rooms, room types CLS ×14, HBV ×8,
-- LFT ×2, BAR prices, inventory; staff reception@, frontoffice@, hk.supervisor@, housekeeper@, maintenance@,
-- technician@, manager@, kitchen@, runner@, fb.manager@harbor.test (same password); a room-service menu (GBP) of its own.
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
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8000-000000000109', 'kitchen@aurora.test', 'KITCHEN@AURORA.TEST', 'Hakan Kitchen', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8000-000000000110', 'runner@aurora.test', 'RUNNER@AURORA.TEST', 'Deniz Runner', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8000-000000000111', 'fb.manager@aurora.test', 'FB.MANAGER@AURORA.TEST', 'Ece Food and Beverage', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8002-000000000108', 'kitchen@harbor.test', 'KITCHEN@HARBOR.TEST', 'Tom Kitchen', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8002-000000000109', 'runner@harbor.test', 'RUNNER@HARBOR.TEST', 'Priya Runner', 'en',
   'Active', 'AQAAAAIAAYagAAAAEF7tCis8TV5vcIGSo7TF1udoQYxh7ArA+JgwH9tJLuLVVLBzJ2fMx8yGyH44eObsUA==', 0, NULL, false, now(), NULL),
  ('0193c000-0000-7000-8002-000000000110', 'fb.manager@harbor.test', 'FB.MANAGER@HARBOR.TEST', 'Oscar Food and Beverage', 'en',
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
  ('0193c000-0000-7000-8000-000000000208', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000108', 'Active', now()),
  ('0193c000-0000-7000-8000-000000000209', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000109', 'Active', now()),
  ('0193c000-0000-7000-8000-000000000210', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000110', 'Active', now()),
  ('0193c000-0000-7000-8000-000000000211', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000111', 'Active', now())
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
   'GM', 'Property', '0193c000-0000-7000-8000-000000000011', now()),
  ('0193c000-0000-7000-8000-000000000312', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000109',
   'KIT', 'Property', '0193c000-0000-7000-8000-000000000011', now()),
  ('0193c000-0000-7000-8000-000000000310', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000110',
   'SRV', 'Property', '0193c000-0000-7000-8000-000000000011', now()),
  ('0193c000-0000-7000-8000-000000000311', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000111',
   'FBM', 'Property', '0193c000-0000-7000-8000-000000000011', now())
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

-- Dining (task 3.4): the room-service outlet, its menu with EU allergen codes (ADR-0027) and simple stock.
INSERT INTO dining.outlets (id, tenant_id, property_id, code, name, accept_timeout_minutes, is_active)
VALUES ('0193c000-0000-7000-8000-00000000d001', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'ROOM-SERVICE', '{"en":"Room service","tr":"Oda servisi","de":"Zimmerservice","ru":"Обслуживание в номерах","ar":"خدمة الغرف"}', 15, true)
ON CONFLICT (id) DO UPDATE SET name = EXCLUDED.name;

INSERT INTO dining.menu_sections (id, tenant_id, outlet_id, name, sort_order)
VALUES
  ('0193c000-0000-7000-8000-00000000d101', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-00000000d001', '{"en":"Starters and salads","tr":"Başlangıçlar ve salatalar","de":"Vorspeisen und Salate","ru":"Закуски и салаты","ar":"المقبلات والسلطات"}', 1),
  ('0193c000-0000-7000-8000-00000000d102', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-00000000d001', '{"en":"Mains","tr":"Ana yemekler","de":"Hauptgerichte","ru":"Основные блюда","ar":"الأطباق الرئيسية"}', 2),
  ('0193c000-0000-7000-8000-00000000d103', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-00000000d001', '{"en":"Desserts","tr":"Tatlılar","de":"Desserts","ru":"Десерты","ar":"الحلويات"}', 3),
  ('0193c000-0000-7000-8000-00000000d104', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-00000000d001', '{"en":"Drinks","tr":"İçecekler","de":"Getränke","ru":"Напитки","ar":"المشروبات"}', 4)
ON CONFLICT (id) DO UPDATE SET name = EXCLUDED.name, sort_order = EXCLUDED.sort_order;

INSERT INTO dining.stock_items (id, tenant_id, property_id, name, unit, quantity_on_hand, low_threshold, low_signalled)
VALUES
  ('0193c000-0000-7000-8000-00000000d201', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'Club sandwich', 'portion', 20, 4, false),
  ('0193c000-0000-7000-8000-00000000d202', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'Sea bass', 'portion', 8, 2, false),
  ('0193c000-0000-7000-8000-00000000d203', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'Baklava', 'portion', 12, 3, false),
  ('0193c000-0000-7000-8000-00000000d204', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'Red wine', 'glass', 30, 6, false)
ON CONFLICT (id) DO NOTHING;

INSERT INTO dining.menu_items (id, tenant_id, outlet_id, section_id, name, description, price_amount, price_currency, allergens, is_available,
                               stock_item_id, station, sort_order)
VALUES
  ('0193c000-0000-7000-8000-00000000d301', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-00000000d001', '0193c000-0000-7000-8000-00000000d101', '{"en":"Red lentil soup","tr":"Kırmızı mercimek çorbası","de":"Rote Linsensuppe","ru":"Суп из красной чечевицы","ar":"شوربة العدس الأحمر"}', '{"en":"With lemon and toasted bread","tr":"Limon ve kızarmış ekmekle","de":"Mit Zitrone und geröstetem Brot","ru":"С лимоном и гренками","ar":"مع الليمون والخبز المحمص"}', 8, 'EUR', '{Celery,Gluten}', true,
   NULL, 'Kitchen', 1),
  ('0193c000-0000-7000-8000-00000000d302', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-00000000d001', '0193c000-0000-7000-8000-00000000d101', '{"en":"Mezze plate","tr":"Meze tabağı","de":"Mezze-Teller","ru":"Ассорти мезе","ar":"طبق المازة"}', '{"en":"Hummus, ezme, haydari, warm pita","tr":"Humus, ezme, haydari, sıcak pide","de":"Hummus, Ezme, Haydari, warmes Fladenbrot","ru":"Хумус, эзме, хайдари, тёплая пита","ar":"حمص، إزمة، حيدري، خبز بيتا دافئ"}', 12, 'EUR', '{Gluten,Milk,Sesame}', true,
   NULL, 'Kitchen', 2),
  ('0193c000-0000-7000-8000-00000000d303', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-00000000d001', '0193c000-0000-7000-8000-00000000d102', '{"en":"Club sandwich","tr":"Club sandviç","de":"Club-Sandwich","ru":"Клаб-сэндвич","ar":"كلوب ساندويتش"}', '{"en":"Chicken, turkey bacon, egg, fries","tr":"Tavuk, hindi füme, yumurta, patates","de":"Hähnchen, Putenbacon, Ei, Pommes","ru":"Курица, бекон из индейки, яйцо, картофель фри","ar":"دجاج، لحم ديك رومي مقدد، بيض، بطاطس"}', 14.5, 'EUR', '{Eggs,Gluten,Milk,Mustard}', true,
   '0193c000-0000-7000-8000-00000000d201', 'Kitchen', 3),
  ('0193c000-0000-7000-8000-00000000d304', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-00000000d001', '0193c000-0000-7000-8000-00000000d102', '{"en":"Grilled sea bass","tr":"Izgara levrek","de":"Gegrillter Wolfsbarsch","ru":"Сибас на гриле","ar":"قاروص مشوي"}', '{"en":"With seasonal greens","tr":"Mevsim yeşillikleriyle","de":"Mit saisonalem Gemüse","ru":"С сезонной зеленью","ar":"مع خضار الموسم"}', 24, 'EUR', '{Fish}', true,
   '0193c000-0000-7000-8000-00000000d202', 'Kitchen', 4),
  ('0193c000-0000-7000-8000-00000000d305', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-00000000d001', '0193c000-0000-7000-8000-00000000d102', '{"en":"Chicken shish with bulgur","tr":"Bulgur pilavlı tavuk şiş","de":"Hähnchenspieß mit Bulgur","ru":"Шашлык из курицы с булгуром","ar":"شيش دجاج مع البرغل"}', '{"en":"Yoghurt and grilled pepper","tr":"Yoğurt ve közlenmiş biber","de":"Joghurt und gegrillte Paprika","ru":"Йогурт и печёный перец","ar":"لبن وفلفل مشوي"}', 18, 'EUR', '{Gluten,Milk}', true,
   NULL, 'Kitchen', 5),
  ('0193c000-0000-7000-8000-00000000d306', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-00000000d001', '0193c000-0000-7000-8000-00000000d103', '{"en":"Pistachio baklava","tr":"Fıstıklı baklava","de":"Pistazien-Baklava","ru":"Пахлава с фисташками","ar":"بقلاوة بالفستق"}', '{}', 7.5, 'EUR', '{Gluten,Milk,Nuts}', true,
   '0193c000-0000-7000-8000-00000000d203', 'Kitchen', 6),
  ('0193c000-0000-7000-8000-00000000d307', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-00000000d001', '0193c000-0000-7000-8000-00000000d104', '{"en":"Fresh orange juice","tr":"Taze portakal suyu","de":"Frisch gepresster Orangensaft","ru":"Свежевыжатый апельсиновый сок","ar":"عصير برتقال طازج"}', '{}', 5, 'EUR', '{}', true,
   NULL, 'Bar', 7),
  ('0193c000-0000-7000-8000-00000000d308', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-00000000d001', '0193c000-0000-7000-8000-00000000d104', '{"en":"Turkish tea","tr":"Çay","de":"Türkischer Tee","ru":"Турецкий чай","ar":"شاي تركي"}', '{}', 3, 'EUR', '{}', true,
   NULL, 'Bar', 8),
  ('0193c000-0000-7000-8000-00000000d309', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-00000000d001', '0193c000-0000-7000-8000-00000000d104', '{"en":"Glass of red wine","tr":"Kadeh kırmızı şarap","de":"Glas Rotwein","ru":"Бокал красного вина","ar":"كأس نبيذ أحمر"}', '{}', 9, 'EUR', '{Sulphites}', true,
   '0193c000-0000-7000-8000-00000000d204', 'Bar', 9),
  ('0193c000-0000-7000-8000-00000000d310', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-00000000d001', '0193c000-0000-7000-8000-00000000d104', '{"en":"Cola","tr":"Kola","de":"Cola","ru":"Кола","ar":"كولا"}', '{"en":"Chilled, 330 ml","tr":"Soğuk, 330 ml","de":"Gekühlt, 330 ml","ru":"Охлаждённая, 330 мл","ar":"مثلجة، 330 مل"}', 3.5, 'EUR', '{}', true,
   NULL, 'Bar', 10)
ON CONFLICT (id) DO UPDATE SET name = EXCLUDED.name, description = EXCLUDED.description, price_amount = EXCLUDED.price_amount,
  allergens = EXCLUDED.allergens, stock_item_id = EXCLUDED.stock_item_id, station = EXCLUDED.station, sort_order = EXCLUDED.sort_order;

-- The concierge's knowledge base (task 4.8, ADR-0033 §2): what the AI concierge may tell guests, per language. Fictional.
INSERT INTO concierge.knowledge_entries (id, tenant_id, property_id, language, title, body, is_active, created_at, updated_at)
VALUES
  ('0193c000-0000-7000-8000-00000000c001', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'en', 'Breakfast', 'Breakfast is served from 07:00 to 10:30 in the Courtyard Restaurant on the ground floor. Room service breakfast can be ordered from 07:00.', true, now(), now()),
  ('0193c000-0000-7000-8000-00000000c002', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'en', 'Wi-Fi', 'The Wi-Fi network is Aurora-Guest. No password is needed; accept the terms on the welcome page.', true, now(), now()),
  ('0193c000-0000-7000-8000-00000000c003', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'en', 'Check-out', 'Check-out is until 12:00. Ask the concierge or reception for a late check-out; reception confirms it.', true, now(), now()),
  ('0193c000-0000-7000-8000-00000000c004', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'en', 'Parking', 'Guest parking is in the garage behind the hotel, 18 EUR per night, charged to the room.', true, now(), now()),
  ('0193c000-0000-7000-8000-00000000c005', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'en', 'Spa and fitness', 'The spa and the fitness room on floor -1 are open daily from 07:00 to 22:00. Towels are provided.', true, now(), now()),
  ('0193c000-0000-7000-8000-00000000c006', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'en', 'Airport transfer', 'Reception books a taxi to the airport; the ride takes about 45 minutes. Please book at least two hours ahead.', true, now(), now()),
  ('0193c000-0000-7000-8000-00000000c011', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'tr', 'Kahvaltı', 'Kahvaltı 07:00–10:30 arasında zemin kattaki Avlu Restoran''da servis edilir. Oda servisi kahvaltısı 07:00''den itibaren sipariş edilebilir.', true, now(), now()),
  ('0193c000-0000-7000-8000-00000000c012', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'tr', 'Wi-Fi ve internet', 'Wi-Fi ağı Aurora-Guest. Şifre gerekmez; karşılama sayfasındaki koşulları onaylayın.', true, now(), now()),
  ('0193c000-0000-7000-8000-00000000c013', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'tr', 'Çıkış', 'Çıkış saati 12:00''dir. Geç çıkış için konsiyerje ya da resepsiyona sorun; resepsiyon onaylar.', true, now(), now()),
  ('0193c000-0000-7000-8000-00000000c014', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'tr', 'Otopark', 'Misafir otoparkı otelin arkasındaki garajdadır; gecelik 18 EUR, oda hesabına yansıtılır.', true, now(), now()),
  ('0193c000-0000-7000-8000-00000000c021', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'de', 'Frühstück', 'Das Frühstück wird von 07:00 bis 10:30 Uhr im Hofrestaurant im Erdgeschoss serviert. Frühstück aufs Zimmer ab 07:00 Uhr.', true, now(), now()),
  ('0193c000-0000-7000-8000-00000000c022', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'de', 'WLAN', 'Das WLAN heißt Aurora-Guest. Ein Passwort ist nicht nötig; bestätigen Sie die Bedingungen auf der Startseite.', true, now(), now()),
  ('0193c000-0000-7000-8000-00000000c031', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'ru', 'Завтрак', 'Завтрак подаётся с 07:00 до 10:30 в ресторане «Дворик» на первом этаже. Завтрак в номер можно заказать с 07:00.', true, now(), now()),
  ('0193c000-0000-7000-8000-00000000c032', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'ru', 'Wi-Fi', 'Сеть Wi-Fi — Aurora-Guest. Пароль не нужен; примите условия на приветственной странице.', true, now(), now()),
  ('0193c000-0000-7000-8000-00000000c041', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'ar', 'الإفطار', 'يُقدَّم الإفطار من 07:00 إلى 10:30 في مطعم الفناء بالطابق الأرضي. يمكن طلب الإفطار إلى الغرفة من 07:00.', true, now(), now()),
  ('0193c000-0000-7000-8000-00000000c042', '0193c000-0000-7000-8000-000000000001', '0193c000-0000-7000-8000-000000000011', 'ar', 'الواي فاي', 'شبكة الواي فاي هي Aurora-Guest. لا حاجة لكلمة مرور؛ وافق على الشروط في صفحة الترحيب.', true, now(), now())
ON CONFLICT (id) DO UPDATE SET title = EXCLUDED.title, body = EXCLUDED.body, is_active = EXCLUDED.is_active;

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
  ('0193c000-0000-7000-8002-000000000207', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000107', 'Active', now()),
  ('0193c000-0000-7000-8002-000000000208', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000108', 'Active', now()),
  ('0193c000-0000-7000-8002-000000000209', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000109', 'Active', now()),
  ('0193c000-0000-7000-8002-000000000210', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000110', 'Active', now())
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
   'GM', 'Property', '0193c000-0000-7000-8002-000000000011', now()),
  ('0193c000-0000-7000-8002-000000000308', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000108',
   'KIT', 'Property', '0193c000-0000-7000-8002-000000000011', now()),
  ('0193c000-0000-7000-8002-000000000309', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000109',
   'SRV', 'Property', '0193c000-0000-7000-8002-000000000011', now()),
  ('0193c000-0000-7000-8002-000000000310', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000110',
   'FBM', 'Property', '0193c000-0000-7000-8002-000000000011', now())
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


-- Dining (task 3.4): the room-service outlet, its menu with EU allergen codes (ADR-0027) and simple stock.
INSERT INTO dining.outlets (id, tenant_id, property_id, code, name, accept_timeout_minutes, is_active)
VALUES ('0193c000-0000-7000-8002-00000000d001', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', 'ROOM-SERVICE', '{"en":"In-room dining","de":"Zimmerservice"}', 15, true)
ON CONFLICT (id) DO UPDATE SET name = EXCLUDED.name;

INSERT INTO dining.menu_sections (id, tenant_id, outlet_id, name, sort_order)
VALUES
  ('0193c000-0000-7000-8002-00000000d101', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-00000000d001', '{"en":"Small plates","de":"Kleine Gerichte"}', 1),
  ('0193c000-0000-7000-8002-00000000d102', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-00000000d001', '{"en":"Mains","de":"Hauptgerichte"}', 2),
  ('0193c000-0000-7000-8002-00000000d103', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-00000000d001', '{"en":"Puddings","de":"Desserts"}', 3),
  ('0193c000-0000-7000-8002-00000000d104', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-00000000d001', '{"en":"Drinks","de":"Getränke"}', 4)
ON CONFLICT (id) DO UPDATE SET name = EXCLUDED.name, sort_order = EXCLUDED.sort_order;

INSERT INTO dining.stock_items (id, tenant_id, property_id, name, unit, quantity_on_hand, low_threshold, low_signalled)
VALUES
  ('0193c000-0000-7000-8002-00000000d201', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', 'Haddock', 'portion', 10, 2, false),
  ('0193c000-0000-7000-8002-00000000d202', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', 'Burger patty', 'portion', 15, 3, false),
  ('0193c000-0000-7000-8002-00000000d203', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', 'Toffee pudding', 'portion', 8, 2, false),
  ('0193c000-0000-7000-8002-00000000d204', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', 'Craft lager', 'bottle', 40, 8, false)
ON CONFLICT (id) DO NOTHING;

INSERT INTO dining.menu_items (id, tenant_id, outlet_id, section_id, name, description, price_amount, price_currency, allergens, is_available,
                               stock_item_id, station, sort_order)
VALUES
  ('0193c000-0000-7000-8002-00000000d301', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-00000000d001', '0193c000-0000-7000-8002-00000000d101', '{"en":"Smoked salmon on rye","de":"Räucherlachs auf Roggenbrot"}', '{"en":"Crème fraîche, capers","de":"Crème fraîche, Kapern"}', 11, 'GBP', '{Fish,Gluten,Milk}', true,
   NULL, 'Kitchen', 1),
  ('0193c000-0000-7000-8002-00000000d302', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-00000000d001', '0193c000-0000-7000-8002-00000000d101', '{"en":"Prawn cocktail","de":"Krabbencocktail"}', '{"en":"Marie Rose sauce, gem lettuce","de":"Marie-Rose-Sauce, Römersalat"}', 10.5, 'GBP', '{Crustaceans,Eggs,Mustard}', true,
   NULL, 'Kitchen', 2),
  ('0193c000-0000-7000-8002-00000000d303', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-00000000d001', '0193c000-0000-7000-8002-00000000d102', '{"en":"Fish and chips","de":"Fish and Chips"}', '{"en":"Beer-battered haddock, mushy peas","de":"Schellfisch im Bierteig, Erbsenpüree"}', 19.5, 'GBP', '{Eggs,Fish,Gluten}', true,
   '0193c000-0000-7000-8002-00000000d201', 'Kitchen', 3),
  ('0193c000-0000-7000-8002-00000000d304', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-00000000d001', '0193c000-0000-7000-8002-00000000d102', '{"en":"Harbour steak burger","de":"Harbour Steakburger"}', '{"en":"Cheddar, pickles, brioche bun","de":"Cheddar, Gurken, Brioche-Brötchen"}', 17, 'GBP', '{Eggs,Gluten,Milk,Mustard,Sesame}', true,
   '0193c000-0000-7000-8002-00000000d202', 'Kitchen', 4),
  ('0193c000-0000-7000-8002-00000000d305', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-00000000d001', '0193c000-0000-7000-8002-00000000d102', '{"en":"Wild mushroom risotto","de":"Waldpilzrisotto"}', '{}', 15, 'GBP', '{Celery,Milk}', true,
   NULL, 'Kitchen', 5),
  ('0193c000-0000-7000-8002-00000000d306', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-00000000d001', '0193c000-0000-7000-8002-00000000d103', '{"en":"Sticky toffee pudding","de":"Sticky Toffee Pudding"}', '{"en":"Vanilla custard","de":"Vanillesauce"}', 7, 'GBP', '{Eggs,Gluten,Milk}', true,
   '0193c000-0000-7000-8002-00000000d203', 'Kitchen', 6),
  ('0193c000-0000-7000-8002-00000000d307', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-00000000d001', '0193c000-0000-7000-8002-00000000d104', '{"en":"English breakfast tea","de":"English Breakfast Tee"}', '{}', 3.5, 'GBP', '{Milk}', true,
   NULL, 'Bar', 7),
  ('0193c000-0000-7000-8002-00000000d308', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-00000000d001', '0193c000-0000-7000-8002-00000000d104', '{"en":"Craft lager","de":"Craft-Lagerbier"}', '{}', 6, 'GBP', '{Gluten}', true,
   '0193c000-0000-7000-8002-00000000d204', 'Bar', 8),
  ('0193c000-0000-7000-8002-00000000d309', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-00000000d001', '0193c000-0000-7000-8002-00000000d104', '{"en":"Cola","de":"Cola"}', '{"en":"Chilled, 330 ml","de":"Gekühlt, 330 ml"}', 3, 'GBP', '{}', true,
   NULL, 'Bar', 9)
ON CONFLICT (id) DO UPDATE SET name = EXCLUDED.name, description = EXCLUDED.description, price_amount = EXCLUDED.price_amount,
  allergens = EXCLUDED.allergens, stock_item_id = EXCLUDED.stock_item_id, station = EXCLUDED.station, sort_order = EXCLUDED.sort_order;

INSERT INTO concierge.knowledge_entries (id, tenant_id, property_id, language, title, body, is_active, created_at, updated_at)
VALUES
  ('0193c000-0000-7000-8002-00000000c001', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', 'en', 'Breakfast', 'Breakfast is served from 06:30 to 10:00 in the Harbour Room. Room service breakfast from 06:30.', true, now(), now()),
  ('0193c000-0000-7000-8002-00000000c002', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', 'en', 'Wi-Fi', 'The Wi-Fi network is Harbor-Guest; the password is on the card in your room.', true, now(), now()),
  ('0193c000-0000-7000-8002-00000000c003', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', 'en', 'Check-out', 'Check-out is until 11:00. Reception can offer a late check-out when the room is not needed.', true, now(), now()),
  ('0193c000-0000-7000-8002-00000000c004', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', 'en', 'Parking', 'The hotel has no car park; the public garage on Quay Street offers guests 15 GBP per day.', true, now(), now()),
  ('0193c000-0000-7000-8002-00000000c021', '0193c000-0000-7000-8002-000000000001', '0193c000-0000-7000-8002-000000000011', 'de', 'Frühstück', 'Frühstück gibt es von 06:30 bis 10:00 Uhr im Harbour Room, aufs Zimmer ab 06:30 Uhr.', true, now(), now())
ON CONFLICT (id) DO UPDATE SET title = EXCLUDED.title, body = EXCLUDED.body, is_active = EXCLUDED.is_active;
COMMIT;
