# Concierge Module

Status: In progress (v0.2: translation; v0.3: the concierge) · Schema: `concierge` · Owner docs: `modules.md` row #12

## 1. Purpose
The AI provider abstraction (ai-concierge.md §2) and everything around it: consent check, redaction, cache, timeouts. In
v0.2 (task 3.6, ADR-0030) it translates the texts guests write in the guest app into the hotel's language. It owns no
business data: it reads the text from GuestServices and records the outcome there. Not the source of truth for requests,
consents or guests.

## 2. Aggregates and key entities
| Entity | Notes |
|---|---|
| **TranslationJob** | One guest text to translate (`source_type` `service-request`, `source_id`), unique per source. `Pending → Done` (translated, not allowed, or unavailable after three attempts: retries after 30 s and 60 s) or `Skipped` (no text, same language). Attempts and the next attempt time; never the text. |
| **TranslationCacheEntry** | Per tenant and property, key SHA-256(source language, target language, redacted text); the **redacted** translation, the provider, simulated or not. Deleted after 30 days. |

Providers (`Ai/`): `IAiProvider` (`TranslateAsync`), `SimulatedAiProvider` (default; phrase book EN/TR/DE/RU/AR + glossary), `GeminiAiProvider` (REST, `Ai:Gemini:*`), `TextRedactor` (A6).

## 3. Features (vertical slices)
| Feature | Type | Endpoint | Permission | Rules | Release | Status |
|---|---|---|---|---|---|---|
| Queue a guest text | Consumer | `guestservices.service-request-created` (guest app, with a language) | system | — | v0.2 | ☑ (3.6) |
| TranslatePendingTexts | Job | property job `concierge.translation`, every 5 s, 10 per run | system | A6, A8, A9 | v0.2 | ☑ (3.6) |
| PruneTranslations | Job | property job `concierge.translation-retention`, daily: cache and finished jobs older than 30 days | system | A9 | v0.2 | ☑ (3.6) |
| Conversations, tools, confirmations | — | — | — | A1–A7 | v0.3 | ☐ |

## 4. Contracts exposed (`Concierge.Contracts`)
- `TranslationSources` (source names). No synchronous API in v0.2.

Uses: `IGuestServicesApi.GetGuestTextAsync` / `RecordTranslationAsync` (orchestrator command, idempotent), `IGuestsApi.AllowsAiProcessingAsync`.

## 5. Events
- Published: none.
- Consumed: `guestservices.service-request-created` → translation job (inbox: once).

## 6. Realtime
None of its own: recording a translation in GuestServices sends its `guestservices.requests-changed` hint.

## 7. Data
`translation_jobs` (unique tenant + source), `translation_cache` (unique tenant + property + key): forced RLS, EF Core filters; `hos_platform` reads only `tenant_id, property_id` of both (property jobs). Inbox `concierge.inbox_messages`.

## 8. Tests
`HospitalityOS.Modules.Concierge.Tests`: **A8** a guest without AiProcessing (none given, or withdrawn) — a recording provider is never called, `NotAllowed` is recorded and staff read the original; with consent the provider gets the redacted text (no e-mail) and staff the restored one; **provider error / timeout** (200 ms) — the request is accepted at once, staff see the original while pending, three failed attempts (fake clock) end in `Unavailable`, a further run calls nothing; **cache** — the same text and language twice: one provider call, the same translation, the cache holds no e-mail; **T1/T2** — the same text in another tenant: the provider is asked again and A's translation is never served; the real composition translates a German phrase with the simulated provider (`simulated: true`) and staff requests are not queued. Unit tests: redaction (and its restore), the simulated provider, the Gemini adapter against a fake handler (URL, key header, body, errors, blocked and empty answers, no key → no request). `DemoEnvironmentTests`: the Demo environment refuses `Ai:Provider=Gemini`.

## 9. Open issues / decisions
ADR-0030 ◆ items for review; Q12 (paid provider) stays open.
