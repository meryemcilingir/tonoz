/**
 * Secrets of e-mailed links (task 3.8, ADR-0024): they arrive in the URL fragment (`#t=…`), which browsers never send to
 * a server or in a `Referer`. The page reads it once and removes it from the address bar, so it is not left in the
 * history or shown on screen.
 */
export function takeLinkSecret(): string | null {
  const hash = window.location.hash.startsWith('#') ? window.location.hash.slice(1) : window.location.hash;
  const secret = new URLSearchParams(hash).get('t');
  if (window.location.hash) {
    history.replaceState(history.state, '', window.location.pathname + window.location.search);
  }
  return secret && secret.length <= 64 ? secret : null;
}

const PENDING_INVITATION = 'hos.pending-invitation';

/**
 * An invitation for an existing account waits here while its holder signs in (session storage: this tab only, gone when
 * the tab closes); the login page sends them back to the invitation right after signing in.
 */
export const pendingInvitation = {
  get: (): string | null => sessionStorage.getItem(PENDING_INVITATION),
  set: (secret: string): void => sessionStorage.setItem(PENDING_INVITATION, secret),
  clear: (): void => sessionStorage.removeItem(PENDING_INVITATION),
};
