/** Where a sign-in goes back to: only an address inside the app, never another site and never the sign-in page. */
export function safeReturn(value: string | null): string {
  // A backslash or a tab can turn "/\evil.example" or "/\t/evil.example" into another site in the browser.
  if (!value || !value.startsWith('/') || /[\\\s]/.test(value)) return '/';
  const base = 'http://app.invalid';
  let url: URL;
  try {
    url = new URL(value, base);
  } catch {
    return '/';
  }
  if (url.origin !== base) return '/';
  const path = `${url.pathname}${url.search}${url.hash}`;
  return path === '/sign-in' || path.startsWith('/sign-in?') || path.startsWith('/sign-in/') ? '/' : path;
}
