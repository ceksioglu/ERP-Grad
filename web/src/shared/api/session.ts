import { createContext, useContext } from 'react';
import { allows, type Policy } from '../roles';
import type { components } from './generated/schema';
import type { Problem } from './problems';

export type SessionUser = components['schemas']['UserDetails'];

/** Why the user was signed out, shown on the sign-in page. */
export type SignOutReason = 'signedOut' | 'expired' | 'passwordChanged' | 'rolesChanged';

export interface SessionValue {
  /** checking: a saved token is being checked; unreachable: the API didn't answer that check. */
  status: 'checking' | 'unreachable' | 'signedOut' | 'signedIn';
  user: SessionUser | null;
  reason: SignOutReason | null;
  /** Null when signed in; else why not. */
  signIn(userName: string, password: string): Promise<Problem | null>;
  signOut(reason?: SignOutReason): void;
  /** Checks the saved token again after "unreachable". */
  recheck(): void;
}

/** Provided by SessionProvider; tests provide their own. */
export const SessionContext = createContext<SessionValue | null>(null);

export function useSession(): SessionValue {
  const session = useContext(SessionContext);
  if (!session) throw new Error('useSession needs a SessionProvider');
  return session;
}

/** Whether the signed-in user passes a write policy; use it to hide actions they can't do. */
export function useCan(policy: Policy): boolean {
  const { user } = useSession();
  return user ? allows(user.roles, policy) : false;
}
