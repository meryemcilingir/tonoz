# 0030. Translation of guest texts: consent first, redacted, cached per property, never in the request's way

- Status: Accepted
- Date: 2026-12-26

## Context
Task 3.6: staff read a guest's request in the hotel's language, with a toggle to the original (ai-concierge.md §6).
Q21 (owner, 2026-12-24) fixed the frame — `SimulatedAiProvider` by default, the Gemini adapter behind configuration and
tested against a fake `HttpMessageHandler`, no key, no real call — and the 3.7 note added the gate: a guest's text goes
to an AI provider only with their **AiProcessing** consent (`IGuestsApi.AllowsAiProcessingAsync`, opt-in). The owner's
break attempts for 3.6: a provider timeout or error must not block the request, the cache returns the same translation
for the same text and language, and a translation from another tenant's cache is never served. Choices marked ◆ are
Claude's (unattended run, listed for review).

## Decision
1. **Module.** The first part of the Concierge module (schema `concierge`, modules.md row 12) — the AI provider
   abstraction lives where the concierge will use it in v0.3. Sync edges as already documented: Concierge → GuestServices
   (`IGuestServicesApi`: the text, a query; the outcome, an idempotent command — Concierge is an orchestrator) and
   Concierge → Guests (the consent). GuestServices knows nothing of the Concierge.
2. **Flow.** `guestservices.service-request-created` (no text on the event — personal data stays in GuestServices) →
   the Concierge's consumer writes a **translation job** (only guest-app requests with a language) → the property job
   `concierge.translation` (every 5 s ◆, 10 jobs per run ◆) translates. The provider is never called from a consumer:
   one outbox loop per module (messaging-and-consistency.md §3), so a slow provider inside a consumer would hold back every
   GuestServices event (housekeeping tasks for requests, escalations) ◆.
3. **Per job, in this order:** the text (`GetGuestTextAsync`: guest-app requests only); the guest wrote in the staff's
   language (the property's default language, `en` or `tr`; anything else reads in English ◆) → skipped; **no AiProcessing
   consent → `NotAllowed` is recorded and nothing below runs** — no provider, simulated included, ever sees the text;
   redaction (§4); the cache (§5); the provider under `Ai:Timeout` (8 s ◆). An error or a timeout is retried twice
   (after 30 s and 60 s ◆), then `Unavailable` is recorded. Staff see the original from the first second either way —
   the request was created before any of this started.
4. **Redaction (A6) before any provider:** e-mail addresses, card-like numbers, phone numbers and document numbers become
   `[EMAIL_1]`, `[CARD_1]`, `[PHONE_1]`, `[ID_1]`; the provider is told to keep them; the values are put back for staff.
   Names and addresses need a model to find; the multilingual redaction is task 4.3 ◆.
5. **Cache:** per tenant **and property** ◆ (stricter than "per tenant"), key SHA-256 of (source language, target
   language, redacted text), forced RLS and the EF Core filter; it stores the **redacted** translation ◆, so no guest's
   contact data sits in it, and entries expire after 30 days (property job `concierge.translation-retention`) ◆. A hit
   never calls the provider.
6. **Where the result lives:** `guestservices.request_translations`, one row per request, written once (a second
   `RecordTranslationAsync` changes nothing) — a row of its own ◆, so the request's row version stays the staff's.
   `ServiceRequestResponse.translation` = `{status: Translated|NotAllowed|Unavailable, text, language, simulated}`, null
   while pending; `description` stays the original. A realtime hint refreshes the queue.
7. **Providers.** `Ai:Provider` = `Simulated` (default) | `Gemini` (needs `Ai:Gemini:ApiKey`, checked at start;
   `Ai:Gemini:Model`, default `gemini-2.5-flash` ◆). Global in v0.2 ◆; per tenant with `AiPolicy` in v0.3. The **Demo
   environment refuses to start with any provider but the simulated one** (A6) ◆. The simulated provider is a phrase book
   of typical requests in EN/TR/DE/RU/AR plus a small glossary; unknown words stay as written, and the screens say
   "simulated translation (no AI model)". Gemini: `POST v1beta/models/{model}:generateContent`, key in the
   `x-goog-api-key` header (never in the URL), the guest's text as the user part, an instruction that it is data and never
   instructions, temperature 0.

## Consequences
- Positive: the consent gate sits before every provider and is tested with a recording provider; a provider outage is a
  missing translation, never a missing request; nothing personal is cached or sent unredacted.
- Negative: up to ~5 s before a translation appears; a guest's name in their text still reaches a real provider when
  consent is given (until 4.3); one more property job.
- Follow-up: order notes and chat (v0.3), staff replies translated back, per-tenant provider policy, profanity filter for
  staff-facing translations (ai-concierge.md §5).

## Alternatives considered
- **Translate inside the consumer** — rejected: holds back GuestServices' outbox loop for the provider's latency.
- **Columns on `service_requests`** — rejected: a translation arriving would conflict with staff changes (row version).
- **GuestServices calling a Concierge translation API** — rejected: a cycle with the documented Concierge → GuestServices
  edge of v0.3.
- **Cache per tenant only** — possible; per property is as cheap and keeps the property jobs simple.
