/** The signed-in tab's token, kept in sessionStorage: it survives a reload and goes with the tab. */
export interface StoredSession {
  accessToken: string;
  /** When the token stops working (ISO 8601); there are no refresh tokens. */
  expiresAt: string;
}

const storageKey = 'erp.session';
const endListeners = new Set<() => void>();

function isStoredSession(value: unknown): value is StoredSession {
  const session = value as StoredSession | null;
  return typeof session?.accessToken === 'string' && typeof session.expiresAt === 'string';
}

export const sessionStore = {
  /** The saved session, unless it has expired. */
  read(): StoredSession | null {
    try {
      const value: unknown = JSON.parse(sessionStorage.getItem(storageKey) ?? 'null');
      if (isStoredSession(value) && Date.parse(value.expiresAt) > Date.now()) return value;
    } catch {
      // unreadable: treat as signed out
    }
    sessionStore.clear();
    return null;
  },

  token(): string | null {
    return sessionStore.read()?.accessToken ?? null;
  },

  save(session: StoredSession): void {
    sessionStorage.setItem(storageKey, JSON.stringify(session));
  },

  clear(): void {
    sessionStorage.removeItem(storageKey);
  },

  /** The API refused the token (401): the session ended, by expiry, a password change or a lock. */
  end(): void {
    endListeners.forEach((listener) => listener());
  },

  onEnd(listener: () => void): () => void {
    endListeners.add(listener);
    return () => endListeners.delete(listener);
  },
};
