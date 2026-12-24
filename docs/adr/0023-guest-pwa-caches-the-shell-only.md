# 0023. The guest app is a PWA that caches its app shell only

- Status: Accepted
- Date: 2026-12-24

## Context
Guests open the guest app from a QR code, often on hotel Wi-Fi of varying quality, and come back to it several times
during a stay. An installable app with an offline shell starts instantly and survives a weak connection (Q20). A
service worker can also cache API responses — but guest data belongs to one stay and is reachable only with that
stay's token, which ends at check-out (G1, ADR-0022).

## Decision
- `@angular/service-worker` for the guest app only: web app manifest (installable), the app shell (index, JS, CSS,
  fonts, icons) prefetched or lazily cached as **assets**.
- **No `dataGroups`**: the service worker never caches API responses. `/api/**` and `/hubs/**` are excluded from the
  navigation fallback and always go to the network. API responses for guests send `Cache-Control: no-store`.
- Nothing tied to the guest token is cached by the service worker: not the token, not the guest JWT, not stay data.
  The token itself lives in `localStorage` under the strict CSP of ADR-0022.
- Offline, the shell shows an offline state in the guest's language instead of stale data.
- A test reads the generated `ngsw.json` and fails if it contains a data group or an `/api` or `/hubs` URL.

## Consequences
- + Fast start and an installable app without a store.
- + A guest's data cannot outlive their stay in the service worker's cache.
- − No offline reading of stay data (bill, requests); accepted — these must be current anyway.
- − A service worker update policy is needed (check for updates on start, reload on the next visit).

## Alternatives considered
- **No service worker**: loses the instant start and installability the owner asked for.
- **Cache API responses with `freshness`**: stale-but-available data would outlive revocation and leak between guests of
  a shared device.
