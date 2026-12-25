# 0024. Invitations and password reset: hashed links, a bounded mail queue, one password surface

- Status: Accepted
- Date: 2026-12-24

## Context
Task 3.8 adds staff invitations and "forgot password". Both send an e-mail with a link that carries a secret, and both
work for people who are not signed in. Q11 decided the delivery stack (MailKit behind an adapter, Mailpit in
development). Open were: where the secret lives until the e-mail is sent, how an invitee who already has an account
accepts, the lifetimes and limits, and who may invite whom (matrix note 1).

## Decision (owner, 2026-12-24)
1. **Secrets.** Invitation and reset links carry 256 random bits in the URL fragment (`/accept-invitation#t=…`,
   `/reset-password#t=…`, like ADR-0022). The database stores only SHA-256; every link is single use. An invitation is
   valid for **7 days**, a reset link for **1 hour**. A new reset link invalidates every earlier unused one; a new
   invitation for the same e-mail in the tenant (or a resend) replaces the pending one.
2. **Mail delivery: a bounded in-memory queue after the commit.** The command commits the hash; the endpoint then
   queues the message (`IMailOutbox`, capacity `Email:QueueCapacity`), and a background service sends it with MailKit
   (`Email:Attempts` tries). The secret exists only in memory until sent — never in the outbox table, a log or an
   exception text (logs carry the kind, the first characters of the hash and the exception type). A full queue or a
   failed send is recorded as the message's **delivery status** (`Queued`/`Sent`/`Failed`), keyed by the hash, on the
   invitation row, so the staff screen shows "e-mail failed — resend". A crash loses queued mail: the inviter resends,
   the user asks for a new reset link. The request never waits for SMTP, so the reset form answers in the same time for
   known and unknown e-mails.
3. **One password surface.** A new e-mail accepts on the invitation page with a name and a new password. An e-mail that
   already has an account is sent to the normal sign-in (its rate limit, lockout and security events) and accepts right
   after it; the signed-in e-mail must be the invitation's, otherwise "this invitation is for another account". The
   acceptance locates the invitation's tenant from the link in a scope of its own, so the caller's token (any tenant, or
   none) never decides where the membership is written.
4. **Tenant lookup.** Invitations are tenant rows (forced RLS); the link finds its tenant through `TenantLocator`
   (ADR-0022) with a column grant on `(token_hash, tenant_id, property_id)` of `identity.invitations`. Reset tokens
   belong to the global user (no tenant, like refresh tokens); `RequestPasswordReset` and `ResetPassword` are the sixth
   and seventh tenant-less requests (ADR-0013 list).
5. **Same answer for every e-mail.** `POST /api/password-resets` answers 202 with no body for known, unknown, disabled
   and rate-limited accounts alike. Limits: 5 requests per minute per IP; at most 3 links per account and hour (the
   fourth gets the same 202 and no e-mail). A successful reset ends every session and clears the lockout.
6. **Who may invite whom.** OW every role but PA (also organisation-wide); GM every role but PA and OW at their own
   property; FDM → REC, HKS → HK, MTS → TEC, FBM → KIT and SRV (a night auditor role would go to FDM; none exists).
   Never for another property. On top of the mapping, an inviter never grants an **administrative or sensitive**
   permission they do not hold. `PermissionClassification` classifies every permission once as administrative,
   sensitive or operational (a test fails for an unclassified one). One exception (owner, 2026-12-25): the owner (OW),
   the accountable top of the organisation, may invite roles with sensitive permissions OW does not hold (GM, FDM, REC
   carry `guests.view-sensitive`); every such invitation writes the security event
   `invitation.sensitive_permission_granted_via_owner_invite` (outcome: the role code). Operational permissions come
   with the role mapping: the templates are not nested (GM does not execute housekeeping tasks).

## Consequences
- + No usable link is ever stored; a database backup cannot accept an invitation or reset a password.
- + The reset form leaks neither existence (same answer, no timing difference from SMTP) nor more than 3 mails/hour.
- + Passwords are only ever checked at sign-in.
- − Queued e-mails are lost when the API restarts before sending them; the UI offers a resend, the user a new link.
- − Production needs SMTP settings (`HOS_SMTP_*`) and the staff app's public URL (`HOS_STAFF_APP_URL`).
- − An account without any active membership cannot sign in (403) and so cannot accept an invitation; reactivating a
  former colleague needs a membership change first (staff management, later).

## Alternatives considered
- **Outbox with the link in the payload**: reliable retries, but the usable link sits in a table until cleanup.
- **Synchronous SMTP in the request**: simplest, but SMTP latency would tell known from unknown e-mails.
- **Password check on the invitation page for existing accounts**: a second password surface without the login's
  limits and events.
- **Strict permission subset for every role**: with the current templates OW could invite almost no one and GM no
  housekeeper, technician, cook or runner.
