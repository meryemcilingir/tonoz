# 0029. File storage: tenant-prefixed keys on a volume, re-encoded images, signed URLs

- Status: Accepted
- Date: 2026-12-26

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
   **insert-only** ◆ (photos are evidence). Up to six per work order ◆, counted under the work order's row lock. Added and
   seen by the reporter, the assignee or a supervisor (`workorders.create` + resource check) ◆; the image is the request
   body (`image/jpeg|png|webp`), not multipart ◆. The list returns signed URLs, never keys.
6. **Operations**: the readiness check `file-storage` encodes a 1×1 image and writes a probe file, so an image without the
   native SkiaSharp assets for its platform (the arm64 smoke test) or an unwritable volume is not ready ◆. nginx allows
   11 MB bodies only on the photo route.

## Consequences
- Positive: no stored photo carries a location; no file is reachable without a fresh signature; the abstraction is ready
  for exports (T5) and other uploads.
- Negative: the volume must be backed up with the database; a URL works for anyone who has it for ten minutes.
- Follow-up: deleting photos with a work order's erasure (none in v0.2), S3 adapter when the stack runs on more than one
  server, thumbnails if lists show photos.

## Alternatives considered
- **ImageSharp** — rejected in Q13 (Six Labors Split License).
- **Serving files from nginx** with `secure_link` — rejected: a second place that knows the signature scheme and the
  tenant layout.
- **A separate URL-signing secret** — rejected for v0.2: one more secret to generate, rotate and forget; HKDF gives an
  independent key from the existing one.
- **Multipart upload** — rejected: a file name and form parsing add nothing the raw body needs; the server ignores the
  client's type anyway.
