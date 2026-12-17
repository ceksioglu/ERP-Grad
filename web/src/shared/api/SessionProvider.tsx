import { useQueryClient } from '@tanstack/react-query';
import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import { api, read } from './client';
import { pendingSaves } from './pending';
import { ApiError, noAnswer, toProblem, type Problem } from './problems';
import { SessionContext, type SessionValue, type SignOutReason } from './session';
import { sessionStore } from './session-store';

type State = Pick<SessionValue, 'status' | 'user' | 'reason'>;

/**
 * Who is signed in. Signing out, or the API refusing the token, clears every cached answer, so the next user never
 * sees the last one's data; the app remounts its screens for each user. A save that got no clear answer stays for
 * its own user only (pending.ts).
 */
export function SessionProvider({ children }: { children: ReactNode }) {
  const queryClient = useQueryClient();
  const [state, setState] = useState<State>(() => ({
    status: sessionStore.read() ? 'checking' : 'signedOut',
    user: null,
    reason: null,
  }));

  const signOut = useCallback(
    (reason: SignOutReason = 'signedOut') => {
      sessionStore.clear();
      // Drop every answer, and stop the reads still on their way, so nothing of this user reaches the next one.
      void queryClient.cancelQueries();
      queryClient.clear();
      setState({ status: 'signedOut', user: null, reason });
    },
    [queryClient],
  );

  /** Reads the token's account; changes state only once the API has answered. */
  const loadUser = useCallback(async () => {
    try {
      const user = await read((signal) => api.GET('/api/auth/me', { signal }));
      pendingSaves.dropOtherUsers(user.userId);
      setState({ status: 'signedIn', user, reason: null });
    } catch (error) {
      const status = error instanceof ApiError ? error.problem.status : 0;
      if (status === 0) setState({ status: 'unreachable', user: null, reason: null });
      else signOut(status === 401 ? 'expired' : 'signedOut');
    }
  }, [signOut]);

  // A token saved by an earlier page load: check it once.
  useEffect(() => {
    const stored = sessionStore.read() !== null;
    // eslint-disable-next-line react-hooks/set-state-in-effect -- loadUser sets state only after the API answers
    if (stored) void loadUser();
  }, [loadUser]);

  // The API refused the token.
  useEffect(() => sessionStore.onEnd(() => signOut('expired')), [signOut]);

  // The token's own end.
  useEffect(() => {
    if (state.status !== 'signedIn') return;
    const session = sessionStore.read();
    if (!session) return;
    const timer = setTimeout(() => signOut('expired'), Math.max(0, Date.parse(session.expiresAt) - Date.now()));
    return () => clearTimeout(timer);
  }, [state.status, signOut]);

  const signIn = useCallback(
    async (userName: string, password: string): Promise<Problem | null> => {
      sessionStore.clear();
      queryClient.clear();
      try {
        const { data, error, response } = await api.POST('/api/auth/login', { body: { userName, password } });
        if (!response.ok || !data) return toProblem(response.status, error);
        sessionStore.save({ accessToken: data.accessToken, expiresAt: data.expiresAt });
      } catch {
        return noAnswer;
      }
      setState({ status: 'checking', user: null, reason: null });
      await loadUser();
      return null;
    },
    [queryClient, loadUser],
  );

  const recheck = useCallback(() => {
    setState({ status: 'checking', user: null, reason: null });
    void loadUser();
  }, [loadUser]);

  const value = useMemo<SessionValue>(
    () => ({ ...state, signIn, signOut, recheck }),
    [state, signIn, signOut, recheck],
  );
  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}
