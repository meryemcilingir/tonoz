# 0029. File storage: tenant-prefixed keys on a volume, re-encoded images, signed URLs

- Status: Accepted
- Date: 2026-12-26 (amended 2026-12-26 after the owner's review: §5 deletion and retention, §7 key rotation)

## Context
Task 3.10 adds photos to work orders. Q13 (owner, 2026-12-24) decided the frame: a Docker volume behind `IFileStorage`,
keys starting with the tenant (and property) id (T5), files served only through short-lived signed URLs, uploads
re-encoded with SkiaSharp (EXIF stripped, resized). This ADR records how. Choices marked ◆ are Claude's (task 3.10,
listed for review).

## Decision
1. **Keys** (`FileKey`, BuildingBlocks): `tenants/{tid}/properties/{pid}/{area}/{name}` — built only from typed ids, lower
   case, a fixed pattern, no `..`; the local storage also checks that the resolved path stays under its root. A write needs
   the key's tenant to be the current tenant; a read under another tenant's key finds nothing.
2. **Storage**: `LocalFileStorage` on the named volume `files` (`/var/lib/hos/files`, `Storage:Root`), writes to a temporary
   file and moves it into place. The interface leaves room for S3/MinIO.
3. **Upload pipeline** (`IImageSanitizer`, `SkiaImageSanitizer`): the size limit (10 MB ◆) before anything else; the
   **magic bytes** must be JPEG, PNG or WebP — only `image/jpeg|png|webp` may be declared (else 415) and which of them is ignored, so SVG (and any script) never reaches a
   decoder; the codec's header must report at most 50 megapixels ◆ (decompression bombs are refused before decoding); the
   image is decoded, the EXIF orientation applied, the longest edge scaled to 1600 px ◆ and written as a **new JPEG**
   (quality 85): the encoder writes no metadata, so EXIF (GPS, device), XMP and comments are gone. Codes
   `storage.not_an_image`, `storage.image_too_large`.
4. **Signed URLs** (`GET /api/files?key&exp&sig`): HMAC-SHA256 over key and expiry (Unix seconds), base64url; valid for
   10 minutes; constant-time comparison. The endpoint is anonymous (an `<img>` sends no token) and the signature is its
   only authority; every failure is the same 403 `storage.link_invalid`, so nobody learns whether a key exists. Responses:
   `Cache-Control: private, max-age=300`, `X-Content-Type-Options: nosniff`, `Content-Security-Policy: default-src 'none';
   sandbox`. The HMAC key is **derived from the access-token signing key with HKDF** and its own purpose label ◆ — no
   second secret to deploy, and a URL signature can never pass as a token signature.
5. **Work order photos** (Maintenance): `maintenance.work_order_photos` (key, size, dimensions, who, when), forced RLS,
   never updated (photos are evidence). Up to six per work order ◆, counted under the work order's row lock. Added and
   seen by the reporter, the assignee or a supervisor (`workorders.create` + resource check) ◆; the image is the request
   body (`image/jpeg|png|webp`), not multipart ◆. The list returns signed URLs, never keys.
   **Deletion (owner, 2026-12-26)** — a photo can show a guest or their belongings, so GDPR erasure must be possible:
   technicians and reporters cannot delete; a manager with the **sensitive** permission `workorders.photos.delete` (GM,
   MTS ◆) deletes one with a reason (`POST /api/work-orders/{id}/photos/{photoId}/deletion`, 1–200 characters). Photos are
   also deleted **automatically 12 months after the work order was completed** (property job `maintenance.photo-retention`,
   with the daily jobs, 200 per run ◆; photos of open work orders stay). Either way the row and the file go and an
   insert-only, audited `maintenance.work_order_photo_deletions` record keeps the work order, the photo id, the kind
   (`Manual`/`Retention`), the reason, who and when — no image, no key. Two deletions of the same photo serialise on the work
   order's row lock (the second gets 404). The file is deleted **before the commit** ◆: if the commit then failed, the row would
   point at a missing file and the delete could simply run again — the failure mode errs towards erasure, never a file the
   database no longer knows. A signed URL handed out earlier stops working at once (the file is gone: 403 like any
   invalid link).
6. **Operations**: the readiness check `file-storage` encodes a 1×1 image and writes a probe file, so an image without the
   native SkiaSharp assets for its platform (the arm64 smoke test) or an unwritable volume is not ready ◆. nginx allows
   11 MB bodies only on the photo route.

7. **Rotating the JWT signing key** (owner, 2026-12-26): the URL key is derived from it (§4), so a rotation invalidates
   every signed URL handed out before — an `<img>` showing a photo then gets 403 and the screen shows the photo as
   unavailable until it lists the photos again (a reload, or the next realtime refresh), which signs fresh URLs with the
   new key. Impact: at most the 10-minute lifetime of a URL; no file, row or key needs migrating. The same rotation
   signs every user out (access tokens), which is the larger effect and the reason a rotation is a planned step
   (deployment.md). If the two ever need separate lifetimes, a dedicated URL secret replaces the HKDF derivation without
   changing stored data.

## Consequences
- Positive: no stored photo carries a location; no file is reachable without a fresh signature; the abstraction is ready
  for exports (T5) and other uploads.
- Negative: the volume must be backed up with the database; a URL works for anyone who has it for ten minutes.
- Photos are no longer kept forever: the 12-month retention and the manager's deletion (§5) close the GDPR gap; a
  deletion record without the image remains as proof of the erasure.
- Follow-up: S3 adapter when the stack runs on more than one server, thumbnails if lists show photos, a sweep for
  files without a row (only possible if a commit fails after a file was deleted — then a row without a file remains,
  never the opposite).

## Alternatives considered
- **ImageSharp** — rejected in Q13 (Six Labors Split License).
- **Serving files from nginx** with `secure_link` — rejected: a second place that knows the signature scheme and the
  tenant layout.
- **A separate URL-signing secret** — rejected for v0.2: one more secret to generate, rotate and forget; HKDF gives an
  independent key from the existing one.
- **Multipart upload** — rejected: a file name and form parsing add nothing the raw body needs; the server ignores the
  client's type anyway.
