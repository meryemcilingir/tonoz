# 0033. AI concierge: grounded answers, a confirmation for every side effect, limits and an emergency bypass

- Status: Accepted
- Date: 2026-12-27

## Context
v0.3 (phase 4) turns the Concierge module (ADR-0030: translation) into a guest-facing chat that answers questions and
acts for the guest: room service, service requests, privacy (DND/MUR), late check-out. ADR-0009 fixed the provider
abstraction; rules A1–A9 fixed the frame. Before building, the owner decided the open points (2026-12-27); this ADR
records them. Points marked ◆ are Claude's choices in the unattended run, listed for review.

## Decision
1. **Provider (Q12).** The public demo and every demo tenant stay on `SimulatedAiProvider` (A6). Gemini runs only
   locally or with a key the owner configures (`Ai:Gemini:ApiKey`); a paid tier is chosen when a real customer exists.
2. **Knowledge base.** Hotel content (hours, amenities, policies) lives in the Concierge module, one entry per property
   and language (`en`, `tr`, `de`, `ru`, `ar`), searched with **PostgreSQL full-text search**: a stored `tsvector` per
   entry built with the entry language's text search configuration (`english`, `turkish`, `german`, `russian`,
   `arabic`), queried with `websearch_to_tsquery` in the same configuration. No new extension or library. Semantic
   search (pgvector) later, with its own ADR.
3. **Grounding (A10).** The concierge answers only from the knowledge base, the menu and the guest's own folio — the
   read-only tools. When none of them gives a match, the answer is "I don't know" and the guest is offered a handover to
   reception. The orchestrator enforces this, not the prompt alone: an answer about the hotel without a grounding result
   in the same turn is replaced by the "I don't know" reply ◆.
4. **Confirmation (A3, amended).** **Every tool with a side effect** — room-service order, service request, privacy
   (DND/MUR), late check-out request, handover to reception — is saved as a *proposal* and executed only after the guest
   taps **Confirm** on a card that shows what the server computed (items, prices, total, room). Read-only tools
   (knowledge base, menu, folio summary) run without one. Typing "yes" never confirms. Proposals expire after 10
   minutes; the confirmation endpoint is idempotent (A4).
5. **Handover.** "Talk to reception" creates a guest request in the new category **Reception** (routed to the front
   office) with a short conversation summary, and the front office is notified. No live staff chat in v0.3.
6. **Consent (A8, A13).** Without the guest's AiProcessing consent, nothing the guest writes reaches any provider. The
   chat shows an **opt-in card** first: what AI processing means, nothing pre-selected, "Allow" records the consent
   through the existing consent model (source: guest), "No thanks" keeps the chat closed and leaves **Write to
   reception** (a plain request, no AI). Never a dark pattern: both buttons look alike, no nagging ◆ (the card is shown
   again only when the guest opens the chat).
7. **Evaluation in CI.** An injection set (≥ 30 prompts) and a golden Q&A set run with the simulated provider on every
   push and must pass **100 %**; Gemini's recorded fixtures (request/response mapping) run in CI too. A live Gemini
   evaluation is a separate, **manually triggered** workflow (key only as a GitHub secret the owner adds): thresholds
   **90 %** golden Q&A, **100 %** injection.
8. **Limits (A5, amended), configurable per property:** per stay **50 messages per day** (the property's local day ◆)
   and **20 tool calls per hour**; room-service orders placed through the chat above **150 in the property currency per
   day** (sum of the stay's chat orders that day, including the new one ◆) go to **reception for approval** instead of
   the kitchen; a tenant's **daily token cap is 200,000** (provider-reported tokens; the simulated provider reports
   estimates ◆). A limit hit answers "please contact reception" and is logged (A7).
9. **No streaming in v0.3:** the full answer arrives at once; the guest sees a typing indicator meanwhile.
10. **Emergencies (A11).** Emergency words (fire, medical, safety — in EN, TR, DE, RU, AR) **bypass the AI**: no provider
    call, consent or not; the chat shows the property's emergency number and reception, and an **urgent** staff
    notification goes out at once (event `concierge.emergency-reported` → Notifications). False positives are accepted:
    a wrongly flagged message costs a phone call, a missed one costs more.
11. **Transcripts (A12).** Messages are kept **30 days**, then deleted (property job); they are part of a guest's GDPR
    erasure (`guests.guest-data-erased`). Redaction (A6) runs before any provider call; the stored transcript keeps the
    guest's words for the 30 days (staff need them for the handover) but the manager log shows the redacted text ◆.
12. **Orchestrator, not business logic.** Each tool maps to one public contract of the owning module (Dining,
    GuestServices, Billing, Guests) and runs that module's own validation; the stay, room, property and tenant come from
    the guest's session (A1) — the model's arguments carry only business values. New synchronous edges: Concierge →
    Billing (query: the guest's folio summary) ◆, Concierge → PropertySetup (query: property settings, currency) ◆;
    Concierge → Dining and → GuestServices gain command contracts (orchestrator calls, each step idempotent).
13. **4.10.** A work order opened from a guest request shows the technician a translation: Maintenance keeps its own copy
    of the translation from an integration event (no new synchronous dependency).

## Consequences
- The "authority without trust" story is testable: every side effect passes one confirmation endpoint with an
  idempotency key, and the injection suite asserts on executed commands, not on wording.
- The simulated provider must cover the scripted intents in five languages well enough for the golden set; this is test
  data maintained with the code.
- A guest without consent still has a working path (write to reception); the AI is an extra, never a gate.
- Full-text search is good enough for a small FAQ per hotel; synonyms and paraphrases beyond stemming need pgvector later.

## Alternatives considered
- **Confirmation only for money tools** (the original A3): rejected by the owner — a request or DND set by an injected
  prompt is an operational side effect the guest did not choose.
- **pgvector now:** a new extension and an embeddings provider call per entry; deferred.
- **Streaming:** better feel, but more moving parts (SSE through nginx, partial redaction); deferred.
