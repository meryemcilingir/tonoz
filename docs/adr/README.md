# Architecture Decision Records

An ADR records one significant decision: context, decision, consequences, alternatives. Accepted ADRs are never rewritten; a changed decision gets a new ADR that supersedes the old one.

## Index

| # | Title | Status |
|---|---|---|
| [0001](0001-modular-monolith.md) | Modular monolith with vertical slices | Accepted |
| [0002](0002-shared-schema-multitenancy-with-rls.md) | Shared-schema multi-tenancy with EF filters and PostgreSQL RLS | Accepted |
| [0003](0003-minimal-outbox-inbox.md) | Minimal own outbox/inbox, additive event versioning | Accepted |
| [0004](0004-cross-module-transaction-exceptions.md) | Eventual consistency by default, two transactional exceptions | Superseded by 0016 |
| [0005](0005-room-status-dimensions.md) | Room status as four independently owned dimensions | Accepted |
| [0006](0006-demo-sandbox-as-tenant.md) | Public demo sandboxes are cloned temporary tenants | Accepted |
| [0007](0007-demo-auth-real-jwt.md) | Demo role switching issues real JWTs | Accepted |
| [0008](0008-own-dispatcher-no-mediatr.md) | Own minimal dispatcher instead of MediatR/AutoMapper/MassTransit | Accepted |
| [0009](0009-ai-provider-abstraction.md) | AI provider abstraction with a simulated provider and two-phase tool execution | Accepted |
| [0010](0010-append-only-folio.md) | Append-only folio ledger | Accepted |
| [0011](0011-fsl-license.md) | Source-available licence (FSL-1.1-ALv2) | Accepted |
| [0012](0012-database-roles-for-rls.md) | Separate database roles for migrations and the application, forced RLS | Accepted |
| [0013](0013-tenantless-sign-in-flow.md) | Tenant-less sign-in flow with user-owned rows under RLS | Accepted |
| [0014](0014-maintenance-jobs-on-platform-role.md) | Scheduled maintenance runs as the platform role, partitions through a definer function | Accepted |
| [0015](0015-angular-material-instead-of-primeng.md) | Angular Material + CDK instead of PrimeNG (PrimeNG 22 licence change) | Accepted |
| [0016](0016-stay-lifecycle-operations-are-atomic.md) | Stay lifecycle operations (check-in, walk-in, extension, room move, check-out) are atomic | Accepted |
| [0017](0017-icon-font-subset-at-build-time.md) | Subset the icon font at build time with HarfBuzz | Accepted |
| [0018](0018-demo-sandbox-cloning.md) | Demo sandboxes: frozen templates, a catalog-driven clone under RLS, prefix id remapping | Accepted |
| [0019](0019-product-name-vs-internal-code-name.md) | Product name (Tonoz) vs internal code name (HospitalityOS / `hos`) | Accepted |
| [0020](0020-check-out-releases-nights-atomically.md) | Check-out releases an early leaver's nights in its own transaction (amends 0016) | Accepted |
| [0021](0021-guarded-room-deactivation.md) | Guarded room deactivation, orchestrated by FrontDesk (amends 0016) | Accepted |
| [0022](0022-guest-access.md) | Guest access: stay-bound secrets in FrontDesk, tenant lookup through the platform role, short guest JWTs | Accepted |
| [0023](0023-guest-pwa-caches-the-shell-only.md) | The guest app is a PWA that caches its app shell only | Accepted |
| [0024](0024-invitations-and-password-reset.md) | Invitations and password reset: hashed links, a bounded mail queue, one password surface | Accepted |
| [0025](0025-guest-profiles-linked-at-booking.md) | Guest profiles are linked in the booking transaction; department views and opt-in consents | Accepted |
| [0026](0026-guest-requests-sla-and-privacy.md) | Guest requests: real-minute SLA, a locked per-stay limit, early check-in through a Reservations query | Accepted |
| [0027](0027-dining-stock-at-placement-and-allergy-snapshots.md) | Dining: stock reserved at placement, allergy snapshots on the order, a Guests query, outlets inside Dining | Accepted |
| [0028](0028-late-charges-after-check-out.md) | Late charges: a charge after check-out goes to the stay's late charges, decided under the folio's row lock | Accepted |
| [0029](0029-file-storage-and-signed-urls.md) | File storage: tenant-prefixed keys on a volume, re-encoded images (SkiaSharp), signed URLs | Accepted |
| [0030](0030-translation-of-guest-texts.md) | Translation of guest texts: consent first, redacted, cached per property, never in the request's way | Accepted |
| [0031](0031-shift-handover-and-open-items.md) | Shift handover from an event-fed list of open items, approved once by someone else | Accepted |
| [0032](0032-hotel-day-simulator-and-per-tenant-clock.md) | Hotel Day Simulator: a virtual clock per demo tenant, scenarios through the real endpoints | Accepted |
| [0033](0033-ai-concierge-grounded-confirmed-limited.md) | AI concierge: grounded answers, a confirmation for every side effect, limits and an emergency bypass | Accepted |
| [0034](0034-guest-recovery-engine.md) | Guest Recovery Engine — signals from own data, one open case, credits as money operations | Accepted |
| [0035](0035-automation-engine-rules-act-as-their-owner.md) | Automation engine — typed rules that act as their owner, with static and run-time loop protection | Accepted |

## Template

```markdown
# NNNN. Title

- Status: Proposed | Accepted | Superseded by NNNN
- Date: YYYY-MM-DD

## Context
What forces are at play? What problem are we solving?

## Decision
What we decided, stated clearly.

## Consequences
Positive, negative, and follow-up work.

## Alternatives considered
Each with the reason it was rejected.
```
