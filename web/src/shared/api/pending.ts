/** A write method, as openapi-fetch names it. */
export type WriteMethod = 'post' | 'put' | 'patch' | 'delete';

/** A save as data, so it can be kept across a reload and sent again exactly. */
export interface SaveRequest {
  method: WriteMethod;
  /** The path as the API documents it: "/api/work-centers/{id}". */
  path: string;
  params?: { path?: Record<string, unknown>; query?: Record<string, unknown> };
  body?: unknown;
}

/** A save without a clear answer yet: Retry sends the same request with the same key. */
export interface PendingSave {
  /** Null for the few writes that must not have one (requests with a password). */
  key: string | null;
  request: SaveRequest;
  startedAt: string;
}

const prefix = 'erp.pending.';

function storageKey(userId: number, saveId: string): string {
  return `${prefix}${userId}.${saveId}`;
}

/**
 * Pending saves, in sessionStorage under their user's id: they survive a reload, an expired session and another
 * account signing in on the same tab, and only their own user ever sees them, with Retry once they're back. Sending
 * one again later is safe: the API keeps every key, and answers a repeated key with what it saved the first time.
 * They go when the tab is closed.
 */
export const pendingSaves = {
  read(userId: number, saveId: string): PendingSave | null {
    try {
      const value = JSON.parse(sessionStorage.getItem(storageKey(userId, saveId)) ?? 'null') as PendingSave | null;
      return value && typeof value.request?.path === 'string' ? value : null;
    } catch {
      return null;
    }
  },

  write(userId: number, saveId: string, pending: PendingSave): void {
    sessionStorage.setItem(storageKey(userId, saveId), JSON.stringify(pending));
  },

  remove(userId: number, saveId: string): void {
    sessionStorage.removeItem(storageKey(userId, saveId));
  },
};

/** A random UUID. crypto.randomUUID needs https, and the company server may be plain http. */
export function newKey(): string {
  const bytes = crypto.getRandomValues(new Uint8Array(16));
  bytes[6] = (bytes[6]! & 0x0f) | 0x40;
  bytes[8] = (bytes[8]! & 0x3f) | 0x80;
  const hex = Array.from(bytes, (byte) => byte.toString(16).padStart(2, '0')).join('');
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}
