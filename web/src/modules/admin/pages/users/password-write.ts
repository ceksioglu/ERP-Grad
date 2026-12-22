import { useCallback, useState } from 'react';
import { withTimeout } from '@/shared/api/client';
import { fieldErrors, toProblem, type Problem } from '@/shared/api/problems';

/** idle: nothing sent. saving: waiting. noAnswer: it may or may not be saved. refused: the API said no. done: saved. */
export type PasswordWriteStatus = 'idle' | 'saving' | 'noAnswer' | 'refused' | 'done';

interface Saved<Data> {
  /** Empty for 204 No Content. */
  data: Data | undefined;
}

interface Answer<Data> {
  data?: Data;
  error?: unknown;
  response: Response;
}

/**
 * A write that carries a password: creating an account or resetting its password. It's sent once, outside useSave,
 * so the password is never kept for a Retry, as on app/ChangePasswordPage.tsx. Without a clear answer it may or may
 * not be saved, and the screen says how to find out.
 */
export function usePasswordWrite<Data>() {
  const [status, setStatus] = useState<PasswordWriteStatus>('idle');
  const [problem, setProblem] = useState<Problem | null>(null);

  /** Sends the request: the API's answer when it saved, else null. */
  const send = useCallback(
    async (call: (signal: AbortSignal) => Promise<Answer<Data>>): Promise<Saved<Data> | null> => {
      setStatus('saving');
      setProblem(null);
      const timeout = withTimeout();
      try {
        const { data, error, response } = await call(timeout.signal);
        if (response.ok) {
          setStatus('done');
          return { data };
        }
        if (response.status === 401) {
          setStatus('idle'); // the session ended: the app goes to sign-in
        } else if (response.status === 408 || response.status >= 500) {
          setStatus('noAnswer');
        } else {
          setProblem(toProblem(response.status, error));
          setStatus('refused');
        }
      } catch {
        setStatus('noAnswer');
      } finally {
        timeout.done();
      }
      return null;
    },
    [],
  );

  const reset = useCallback(() => {
    setStatus('idle');
    setProblem(null);
  }, []);

  return { status, problem, fieldErrors: fieldErrors(problem), busy: status === 'saving', send, reset };
}
