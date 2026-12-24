# Conventions

## 1. C# / backend
- File-scoped namespaces; `internal` by default; `sealed` classes by default; records for DTOs, commands, events.
- Nullable reference types enabled; warnings are errors.
- Strongly typed ids (`readonly record struct ReservationId(Guid Value)`).
- Async all the way; every async method takes a `CancellationToken`.
- Expected business failures → `Result<T>` with typed errors (`Error.NotFound`, `Error.Conflict`, `Error.Validation`, `Error.Forbidden`, domain-specific codes like `reservations.no_availability`). Exceptions only for bugs and infrastructure failures.
- No static `DateTime.Now`/`UtcNow`; inject `IClock`. Tests use the run's `TestClock` (`@now` in test SQL, `Stopwatch` for timeouts), never the machine's date (`TestClockGuardTests`).
- No service locator; constructor injection.
- Domain objects protect invariants: private setters, factory methods, no public collections (expose `IReadOnlyList`).
- Logging with message templates, never string interpolation.

## 2. Naming
| Thing | Convention | Example |
|---|---|---|
| Command | Imperative verb + noun | `CheckInGuest`, `PostCharge` |
| Query | `Get…` / `Search…` | `SearchAvailability` |
| Domain/integration event | Past tense | `StayCheckedIn` |
| Event type string | `<module>.<kebab-past-tense>` | `frontdesk.stay-checked-in` |
| Permission | `<area>.<action>` | `reservations.create` |
| Endpoint | REST, plural nouns, actions as sub-resources for non-CRUD | `POST /api/stays/{id}/check-out` |
| DB | snake_case, schema per module | `reservations.room_assignments` |
| Tests | `RuleId_condition_expected` or `Feature_condition_expected` | `R6_overlapping_assignment_rejected_by_database` |

**Product name.** The user-visible product name is not final (ADR-0019), so code never spells it. It has exactly one source per layer: `PRODUCT_NAME` in `frontend/libs/shared/util/src/lib/product.ts` (wordmarks, tab titles via `provideProductIdentity`, head meta tags; route titles name only the page) and `Product:Name` in the API's `appsettings.json` (OpenAPI title and description). `nx lint shared-util` (`tools/product-name/check-product-name.mjs`) and `ProductNameTests` fail when the literal appears anywhere else in `frontend/apps`, `frontend/libs` or `backend/src`. Documentation keeps the literal name; a rename updates it by search.

## 3. API
- JSON camelCase; ISO 8601 dates; `date` for business dates; money as `{ "amount": "120.0000", "currency": "EUR" }` (amount as string to avoid float issues in JS).
- Errors: RFC 9457 ProblemDetails with `code`, `errors` (validation), `traceId` (W3C trace id, searchable in the observability UI). Endpoints map results with `ToHttpResult()` (`BuildingBlocks.Infrastructure/Http`); handlers never return HTTP types.

  | `ErrorType` | HTTP | Example code |
  |---|---|---|
  | `Validation` | 400 | `request.validation_failed` (with `errors`: camelCase field path → messages) |
  | `Unauthorized` | 401 | `auth.invalid_credentials` (sign-in flow only; a missing/invalid access token is `auth.unauthenticated`) |
  | `Forbidden` | 403 | `billing.reversal_above_limit` |
  | `NotFound` | 404 | `reservations.not_found` |
  | `Conflict` | 409 | `reservations.stale_version` |
  | `BusinessRule` | 422 | `reservations.no_availability` |
  | unhandled exception | 500 | `server.unexpected_error` (no exception details in the response) |
- Every endpoint declares its access rule: `RequirePermission(Permissions.X)`, or an exemption with a reason for
  infrastructure probes and the sign-in flow (`AllowAnonymousWithoutPermission`, `RequireAuthenticatedWithoutPermission`);
  the API does not start otherwise. Responses carrying tokens are `Cache-Control: no-store`.
- Every response carries `X-Correlation-Id` (taken from the request when it is a safe value of ≤ 64 characters, otherwise generated).
- Pagination: cursor-based for feeds (timeline), page/size for admin lists.
- Versioning: URL prefix `/api/v1` reserved; breaking changes avoided in v0.x by additive design.
- `Idempotency-Key` required on: create reservation, walk-in, check-in, check-out, post charge, record payment, reverse entry, place order, confirm tool invocation. Their commands implement `IIdempotentCommand`. Same key + same body → the stored response with `Idempotent-Replayed: true`; same key + other body → 422 `idempotency.key_reused`; still running → 409 `idempotency.request_in_progress`; missing → 400 `idempotency.key_required` (rule E5).
- OpenAPI generated from endpoints; it is the contract for the generated frontend client.

## 4. Frontend
- Standalone, `OnPush`, signals; no `any`; strict TypeScript.
- File names kebab-case; one component per file; `*.store.ts` for stores.
- Smart (feature) vs presentational (ui) components; ui components have no injected services except pure ones.
- All user-visible text through i18n keys.
- Dates/money only via shared formatters (property timezone/currency).

## 5. Git
- Trunk-based: `main` always releasable; short-lived branches `feat/…`, `fix/…`, `docs/…`.
- Conventional Commits: `feat(reservations): add availability search`, `fix(billing): …`, `docs(adr): …`, `test(frontdesk): …`, `chore: …`.
- Each commit builds; PRs (even solo) used for larger changes to keep a readable history for reviewers.
- Tags `v0.1.0`, …; CHANGELOG generated from commits and edited by hand.

## 6. Documentation
- Behaviour changes update `02-domain/*` and the module doc in the same commit.
- New decision → ADR (`adr/NNNN-title.md`); never edit an accepted ADR's decision, supersede it.
- New integration event → event catalog row.
- New permission → permission matrix.
