/** Optional text as the API keeps it: trimmed, or null when empty. */
export function orNull(text: string): string | null {
  return text.trim() || null;
}
