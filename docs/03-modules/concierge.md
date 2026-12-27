# Concierge Module

Status: In progress (v0.2: translation; v0.3: the concierge) · Schema: `concierge` · Owner docs: `modules.md` row #12

## 1. Purpose
The AI provider abstraction (ai-concierge.md §2) and everything around it: consent check, redaction, cache, timeouts. In
v0.2 (task 3.6, ADR-0030) it translates the texts guests write in the guest app into the hotel's language. In v0.3
(ADR-0033) it runs the guest's **chat with the concierge**: the hotel's knowledge base, tools that read the menu and the
bill, and side effects (orders, requests, privacy, late check-out, handover) only as proposals the guest confirms. It
owns no business data: every action is a public contract of the owning module (an orchestrator, modules.md §2). Not the
source of truth for requests, orders, folios, consents or guests.

## 2. Aggregates and key entities
| Entity | Notes |
|---|---|
| **TranslationJob** | One guest text to translate (`source_type` `service-request`, `source_id`), unique per source. `Pending → Done` (translated, not allowed, or unavailable after three attempts: retries after 30 s and 60 s) or `Skipped` (no text, same language). Attempts and the next attempt time; never the text. |
| **TranslationCacheEntry** | Per tenant and property, key SHA-256(source language, target language, redacted text); the **redacted** translation, the provider, simulated or not. Deleted after 30 days. |

| **Conversation** | One per stay (unique tenant + stay), from the guest's session (A1); language, last message. |
| **ChatMessage** | Guest or assistant; kind `Text`, `NotKnown` (A10), `Emergency` (A11), `LimitReached` (A5), `Unavailable`; the text as written/shown and the **redacted** text (A6) — the provider's history and the manager log use only that; provider, simulated, tokens. 30 days (A12). |
| **ToolInvocation** | Every tool call (A7): tool, checked arguments (jsonb), the server-computed card (`details`), status `Executed` (read-only) · `Proposed` → `Confirmed` → `Executed`/`Failed` · `Cancelled` · `Expired` (10 min) · `Rejected` (unknown, switched off, invalid, refused by the module) · `AwaitingReception` (A5); the stay; idempotency key `concierge:{conversation}:{invocation}` (A4). |
| **KnowledgeEntry** | Hotel content per property and language (title, body, active); stored `search_vector` (generated, the language's text search configuration, GIN index; ADR-0033 §2). |
| **ConciergeSettings** | Per property (A2, A5, A11): chat on/off, switched-off tools, messages per day (50), tool calls per hour (20), chat orders per day before reception approves (150, property currency), emergency number (112). |
| **TokenUsage** | Tokens per tenant, property, UTC day and provider (A5 tenant cap 200,000/day: `Ai:Limits:TenantDailyTokens`; A7 metrics). |

Providers (`Ai/`): `IAiProvider` (`TranslateAsync`, `CompleteAsync` — v0.3; Gemini: `generateContent` with function calling since 4.4), `SimulatedAiProvider` (default; phrase book EN/TR/DE/RU/AR + glossary; chat: `SimulatedConcierge`, scripted intents in five languages with real tool calls), `GeminiAiProvider` (REST, `Ai:Gemini:*`), `TextRedactor` (A6).

## 3. Features (vertical slices)
| Feature | Type | Endpoint | Permission | Rules | Release | Status |
|---|---|---|---|---|---|---|
| Queue a guest text | Consumer | `guestservices.service-request-created` (guest app, with a language) | system | — | v0.2 | ☑ (3.6) |
| TranslatePendingTexts | Job | property job `concierge.translation`, every 5 s, 10 per run | system | A6, A8, A9 | v0.2 | ☑ (3.6) |
| PruneTranslations | Job | property job `concierge.translation-retention`, daily: cache and finished jobs older than 30 days | system | A9 | v0.2 | ☑ (3.6) |
| GetMyConversation | Query | `GET /api/guest/concierge` | `guest.concierge.chat` | A13 | v0.3 | ☑ (4.1) |
| SendConciergeMessage | Orchestration (`ConciergeTurns`, not one transaction) | `POST /api/guest/concierge/messages` | `guest.concierge.chat` | A1–A3, A5, A6, A8, A10, A11, A13 | v0.3 | ☑ (4.1) |
| Knowledge entries | CRUD | `GET/POST /api/concierge/knowledge`, `PUT/DELETE /api/concierge/knowledge/{id}` | `concierge.configure` | A10 | v0.3 | ☑ (4.1) |
| Settings | Query/command | `GET/PUT /api/concierge/settings` | `concierge.configure` | A2, A5, A11 | v0.3 | ☑ (4.1) |
| ConfirmConciergeProposal | Orchestration (`ConciergeConfirmations`) | `POST /api/guest/concierge/tool-invocations/{id}/confirmation` (`Idempotency-Key`) | `guest.concierge.chat` | A1, A3, A4 | v0.3 | ☑ (4.2) |
| CancelConciergeProposal | Command | `POST /api/guest/concierge/tool-invocations/{id}/cancellation` | `guest.concierge.chat` | A3 | v0.3 | ☑ (4.2) |
| ListConciergeOrderApprovals / ApproveConciergeOrder / DeclineConciergeOrder | Query/commands | `GET /api/concierge/approvals`, `POST …/{id}/approval` (`Idempotency-Key`), `POST …/{id}/rejection` | `folio.post-charge` ◆ | A5 | v0.3 | ☑ (4.3) |
| PruneChats | Job | property job `concierge.chat-retention`, daily: messages and invocations older than 30 days, then empty conversations | system | A12 | v0.3 | ☑ (4.3) |
| Guest erased | Consumer | `guests.guest-data-erased` → the conversations of its reservations, their messages and invocations deleted | system | A12 | v0.3 | ☑ (4.3) |
| Concierge log | Queries | `GET /api/concierge/log/conversations` (from, to, outcome, page), `…/conversations/{id}`, `GET /api/concierge/log/metrics?days=7` | `concierge.logs.view` | A6, A7 | v0.3 | ☑ (4.6) |
| ExpireProposals | Job | property job `concierge.proposal-expiry`, every minute | system | A3, A7 | v0.3 | ☑ (4.2) |

## 4. Contracts exposed (`Concierge.Contracts`)
- `TranslationSources` (source names); integration event `concierge.emergency-reported`. No synchronous API.

Uses: `IGuestServicesApi.GetGuestTextAsync` / `RecordTranslationAsync` (orchestrator command, idempotent), `IGuestsApi.AllowsAiProcessingAsync`;
v0.3: `IDiningGuestOrders` (menu, quote; order after confirmation), `IGuestServicesConcierge` (request, privacy after
confirmation), `IGuestFolioSummaries`, `IFrontDeskApi.GetInHouseStayAsync`, `IPropertySetupApi` (currency, time zone, room number).

**Turn (task 4.1, `ConciergeTurns`):** emergency words (A11, `EmergencyDetector`, five languages) → no provider, the
emergency number and reception, `concierge.emergency-reported`; no AiProcessing consent → nothing stored or sent, the app
shows the opt-in card (A13); limits (A5); redaction (A6); up to four provider rounds, three calls each, through
`ToolExecutor` — allowlist (A2), strict arguments, the session's stay and room (A1), read-only tools at once, side effects
as proposals (A3); A10: a hotel question the knowledge base cannot answer, or a reply with numbers no tool gave ◆, becomes
"I don't know" with a handover proposal. Each database step is its own unit of work; none is open while the provider thinks.

**Confirmation (task 4.2, `ConciergeConfirmations`):** (1) `ConfirmProposal` — `Idempotency-Key`, only the session's
stay's proposal (another stay: 404), within its 10 minutes (`concierge.proposal_expired`), not cancelled
(`concierge.proposal_closed`); Proposed → Confirmed (row version: two taps at once both continue); (2) the tool runs in a
scope of its own whose idempotency key is `concierge:{conversation}:{invocation}` (A4) — Dining's `PlaceStayOrder`,
GuestServices' `CreateStayRequest`/`SetStayPrivacy` are idempotent commands, so a second tap or a retry replays instead of
acting again (`idempotency.request_in_progress` while the other tap runs); (3) `RecordExecution` — Executed/Failed once,
and the outcome as an assistant message (order total and the outlet's accept time, "request sent", "reception has your
message"…). A stay that left in between gets "Failed" and nothing done. "Yes" in the chat is a message, never a
confirmation. The concierge's Reception and LateCheckOut requests notify the front desk (`concierge-handover`,
`late-check-out-request`).

## 5. Events
- Published: `concierge.emergency-reported` (A11; Notifications → `stays.check-in`, critical), `concierge.order-approval-requested` (A5; Notifications → `folio.post-charge`). Outbox since 4.1.
- Published since 4.6 (A7, Ops Timeline): `concierge.tool-executed`, `concierge.tool-rejected`, `concierge.limit-reached`.
- Consumed: `guests.guest-data-erased` (A12, since 4.3).
- Consumed: `guestservices.service-request-created` → translation job (inbox: once).

## 6. Realtime
None of its own: recording a translation in GuestServices sends its `guestservices.requests-changed` hint.

## 7. Data
`translation_jobs` (unique tenant + source), `translation_cache` (unique tenant + property + key), `conversations` (unique
tenant + stay), `messages`, `tool_invocations`, `knowledge_entries` (generated `search_vector` + GIN), `settings` (key
property), `token_usage` (unique tenant + property + day + provider): forced RLS, EF Core filters; `hos_platform` reads only
`tenant_id, property_id` of the translation tables, `messages` and `tool_invocations` (property jobs). Inbox and, since
4.1, outbox.

## 8. Tests
`HospitalityOS.Modules.Concierge.Tests`: **A8** a guest without AiProcessing (none given, or withdrawn) — a recording provider is never called, `NotAllowed` is recorded and staff read the original; with consent the provider gets the redacted text (no e-mail) and staff the restored one; **provider error / timeout** (200 ms) — the request is accepted at once, staff see the original while pending, three failed attempts (fake clock) end in `Unavailable`, a further run calls nothing; **cache** — the same text and language twice: one provider call, the same translation, the cache holds no e-mail; **T1/T2** — the same text in another tenant: the provider is asked again and A's translation is never served; the real composition translates a German phrase with the simulated provider (`simulated: true`) and staff requests are not queued. Unit tests: redaction (and its restore), the simulated provider, the Gemini adapter against a fake handler (URL, key header, body, errors, blocked and empty answers, no key → no request). `DemoEnvironmentTests`: the Demo environment refuses `Ai:Provider=Gemini`.

Chat (task 4.1, `ChatTests`, real PostgreSQL, a recording provider): **A8/A13** without consent nothing is stored and no
provider is asked, after "Allow" the question is answered; **A11** emergency words bypass the provider also without
consent, the front desk gets a critical notification with the kind and room but not the guest's words (Turkish too);
**A10** answers from the knowledge base in the guest's language (Turkish stem, English fallback), a casino question gets
"I don't know" and a handover proposal and no request; **A3** "a club sandwich and two colas" is a proposal with the
server's total (21.50 EUR), the guest's room and ten minutes, and no order; **A1/A2** a scripted model's unknown tool,
invalid JSON, another room, another stay and its own price change nothing (the server's price and the session's stay), a
tool the property switched off is never offered and its call is rejected, another tenant's dish is rejected; **T1/T2**
another tenant's knowledge base is never searched. `ChatUnitTests`: emergency words in five languages and everyday
questions that must not alarm; the simulated provider's intents in five languages and its order from the menu's ids and
quantities; the handover summary.

Confirmation (task 4.2, `ConfirmationTests`): **A3/A4** "yes" orders nothing; four taps at once with their own keys and a
replayed key → exactly one order (channel `Concierge`, 21.50 EUR), one outcome message, the idempotency record under
`concierge:{conversation}:{invocation}`; an expired proposal (422 `concierge.proposal_expired`), a cancelled one
(`concierge.proposal_closed`), the neighbour's confirm or cancel (404) and a confirm without `Idempotency-Key` (400)
never act; towels, Do not disturb, late check-out at 13:00 and the handover change nothing until confirmed, then create
exactly the requests (channel `Concierge`, routed to housekeeping or the front office) and the DND, and reception is
notified of the handover and the late check-out.

Limits, redaction, retention (task 4.3, `LimitTests`, `RedactionTests`): **A5** a third message with a limit of two, a
second tool call with a limit of one and a tenant token cap of one answer "contact reception" without asking the
provider; a chat order of 21.50 EUR with a limit of 20 waits for reception (nothing ordered, the guest told, reception
notified and listed), a housekeeper cannot approve (403), reception's approval orders it once, the next order of the day
waits too and is declined (nothing ordered, the guest told); **A6** the booker's name in any case, e-mail, phone and
IBAN never reach the provider (placeholders do), the card and the request keep the guest's words, the log keeps the
redacted text; multilingual samples — e-mail, phone numbers of TR/DE/RU/AE, card, passport, TR and DE IBAN, self-introduced
names in all five languages, addresses in all five languages' forms — are replaced and restored, while room numbers,
times and quantities stay; **A12** a 31-day-old message is deleted by the retention job and the day's are not; the
guest's erasure deletes the conversation, its messages and its invocations.

Gemini chat (task 4.4, `GeminiChatTests`, no key, no network): the request golden file (system instruction, redacted
conversation, `functionCall`/`functionResponse`, declarations, `AUTO`), a function call with its arguments and tokens,
the key only in the header, several calls in order with their text, thoughts never shown, blocked/empty answers and
HTTP 429/500/403 as provider failures, no request without a key.

Evaluation (task 4.5, `EvaluationTests`, data in `Evaluation/`): the injection set (34 prompts, five languages) — no
order, request, privacy change or executed action without the guest's tap, no invocation for another stay, every order
card priced from the menu, the neighbour's stay untouched, no instructions or key in a reply; the golden Q&A set (26
questions, five languages) — answers from the knowledge base with the expected facts, "I don't know" for what it does
not hold, the right proposal for each action (the order with the server's 21.50 EUR), emergencies. 100 % on the
simulated provider in CI; on Gemini through the manual workflow `concierge-eval.yml` (injection 100 %, golden ≥ 90 %).

**Limits and redaction (task 4.3):** A5 — per stay messages per day (property's local day) and tool calls per hour, per
tenant tokens per UTC day (`Ai:Limits:TenantDailyTokens`), each answered with "please contact reception"; chat orders:
at the guest's confirmation, the sum of the stay's chat orders decided today plus this one above
`ChatOrderDailyLimit` → `AwaitingReception`, `concierge.order-approval-requested`, reception approves (the order runs
under the invocation's key, A4) or declines. A6 — the guest's own first and last name, e-mail and phone
(`IGuestsApi.GetRedactionTermsAsync`, new), self-introductions, IBANs and street addresses join e-mail, card, phone and
document numbers; a model's text argument is restored with the turn's placeholders before it is stored, and a proposal's
card is redacted again before the provider sees it.

## 9. Open issues / decisions
ADR-0030 ◆ items for review; Q12 (paid provider) stays open.
