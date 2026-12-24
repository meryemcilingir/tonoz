/**
 * Reads one value from the URL fragment (`#t=…`, `#c=…`) and removes the fragment from the address bar and history:
 * guest secrets travel only in the fragment, which browsers never send to a server or in a `Referer` (ADR-0022).
 */
export function takeFragmentValue(key: string): string | null {
  const hash = window.location.hash.startsWith('#') ? window.location.hash.slice(1) : window.location.hash;
  const value = new URLSearchParams(hash).get(key);
  if (window.location.hash) {
    history.replaceState(history.state, '', window.location.pathname + window.location.search);
  }
  return value && value.length <= 64 ? value : null;
}
