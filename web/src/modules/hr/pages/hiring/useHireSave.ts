import { useQueryClient, type QueryKey } from '@tanstack/react-query';
import { useEffect, useRef, useState } from 'react';
import { api, read, withTimeout } from '@/shared/api/client';
import type { components } from '@/shared/api/generated/schema';
import { newKey, type SaveRequest } from '@/shared/api/pending';
import { fieldErrors, toProblem, type Problem } from '@/shared/api/problems';
import type { Save, SaveStatus, TypedSaveRequest } from '@/shared/api/saves';
import { useSession } from '@/shared/api/session';
import { sessionStore } from '@/shared/api/session-store';
import {
  fingerprint,
  forgetHire,
  loadHireReceipts,
  rememberHire,
  type HireReceipt,
  type HireRequest,
} from './hire-recovery';

type Saved = components['schemas']['EmploymentSaved'];
type Notice = 'checking' | 'reenter' | 'foreign' | 'blocked' | 'secure' | 'mismatch' | null;
type State = { status: SaveStatus; problem: Problem | null; pending: SaveRequest | null };
const idle: State = { status: 'idle', problem: null, pending: null };

function classify(records: HireReceipt[], userId: number): Notice {
  const own = records.filter((record) => record.account === userId);
  if (own.length > 1) return 'blocked';
  if (own.length === 1) return 'reenter';
  return records.length ? 'foreign' : null;
}

export function useHireSave({
  refresh,
  onSaved,
}: {
  refresh: readonly QueryKey[];
  onSaved: (result: Saved) => void;
}): Save<Saved> & { notice: Notice } {
  const userId = useSession().user?.userId ?? 0;
  const queryClient = useQueryClient();
  const shown = useRef(false);
  const sending = useRef(false);
  const [state, setState] = useState<State>(idle);
  const [notice, setNotice] = useState<Notice>('checking');

  useEffect(() => {
    shown.current = true;
    let cancelled = false;
    const token = sessionStore.token();
    if (typeof globalThis.crypto?.getRandomValues !== 'function') {
      // eslint-disable-next-line react-hooks/set-state-in-effect -- the platform capability must gate the form
      setNotice('secure');
    } else {
      void loadHireReceipts().then(
        (records) => {
          if (!cancelled && shown.current && sessionStore.token() === token) setNotice(classify(records, userId));
        },
        () => {
          if (!cancelled && shown.current && sessionStore.token() === token) setNotice('blocked');
        },
      );
    }
    return () => {
      cancelled = true;
      shown.current = false;
    };
  }, [userId]);

  async function reload() {
    await Promise.all(
      refresh.map(async (queryKey) => {
        await queryClient.invalidateQueries({ queryKey, refetchType: 'none' });
        await queryClient.refetchQueries({ queryKey, type: 'active' }, { throwOnError: true });
      }),
    );
  }

  async function run(request: SaveRequest) {
    if (sending.current || !userId || typeof globalThis.crypto?.getRandomValues !== 'function') return;
    sending.current = true;
    setState({ status: 'saving', problem: null, pending: request });
    const wasPending = state.pending !== null;
    const token = sessionStore.token();
    const current = () => shown.current && sessionStore.token() === token;
    let record: HireReceipt | undefined;
    const requestBody = request.body as HireRequest;
    try {
      const records = await loadHireReceipts();
      if (!current()) return;
      const condition = classify(records, userId);
      const own = condition === 'reenter' ? records.find((r) => r.account === userId) : undefined;
      if (!own && (wasPending || notice === 'reenter' || notice === 'mismatch')) {
        if (current()) {
          setNotice('blocked');
          setState(idle);
        }
        return;
      }
      if (condition && !own) {
        if (current()) {
          setNotice(condition);
          setState(idle);
        }
        return;
      }
      const key = own?.key ?? newKey();
      const digest = await fingerprint(key, requestBody);
      if (!current()) return;
      if (own && own.fingerprint !== digest) {
        setNotice('mismatch');
        setState(idle);
        return;
      }
      record = own ?? { account: userId, key, fingerprint: digest };
      if (!own) rememberHire(record);
      setNotice(null);
      const timeout = withTimeout();
      try {
        const { data, error, response } = await api.POST('/api/hr/employments', {
          body: requestBody,
          params: { header: { 'Idempotency-Key': record.key } },
          signal: timeout.signal,
        });
        if (!current()) return;
        if (!response.ok) {
          // The API serializes identical keys and replays a committed success first.
          // An unknown/conflicting 409 is not proof that the original hire was refused.
          // A first 403 is definitive, but a retry 403 can mask an earlier committed request.
          const problem = toProblem(response.status, error);
          const definitive =
            [400, 404, 422].includes(problem.status) ||
            (problem.status === 403 && !own && !wasPending) ||
            (problem.status === 409 && !['idempotency_key_conflict', 'error'].includes(problem.code));
          if (definitive) {
            forgetHire(record);
            setState({ status: 'refused', problem, pending: null });
            return;
          }
          throw new Error('uncertain hire');
        }
        if (
          !data ||
          !Number.isInteger(data.employeeId) ||
          !Number.isInteger(data.employmentId) ||
          data.hiredOn !== requestBody.hiredOn ||
          data.status !== 'ACTIVE'
        )
          throw new Error('unverified hire');
        const history = await read((signal) =>
          api.GET('/api/hr/employments/{employeeId}/history', {
            params: { path: { employeeId: data.employeeId } },
            signal,
          }),
        );
        if (!current()) return;
        if (!history.some((row) => row.employmentId === data.employmentId && row.hiredOn === data.hiredOn)) {
          throw new Error('hire history not yet verified');
        }
        forgetHire(record);
        setState({ status: 'saved', problem: null, pending: null });
        onSaved(data);
        if (!current()) return;
        try {
          await reload();
        } catch {
          if (current()) setState({ status: 'refreshFailed', problem: null, pending: null });
        }
      } finally {
        timeout.done();
      }
    } catch {
      if (current()) {
        if (record) setState({ status: 'pending', problem: null, pending: request });
        else {
          setNotice('blocked');
          setState(idle);
        }
      }
    } finally {
      sending.current = false;
    }
  }

  return {
    ...state,
    notice,
    fieldErrors: fieldErrors(state.problem),
    locked:
      state.status === 'saving' ||
      state.status === 'pending' ||
      notice === 'checking' ||
      notice === 'foreign' ||
      notice === 'blocked' ||
      notice === 'secure',
    save: (request: TypedSaveRequest<Saved>) => run(request),
    retry: async () => {
      if (state.pending) await run(state.pending);
    },
    refresh: async () => {
      const token = sessionStore.token();
      const current = () => shown.current && sessionStore.token() === token;
      if (!current()) return;
      try {
        await reload();
        if (current()) setState({ status: 'saved', problem: null, pending: null });
      } catch {
        if (current()) setState({ status: 'refreshFailed', problem: null, pending: null });
      }
    },
    reset: () => {
      if (state.status !== 'saving' && state.status !== 'pending') {
        setState(idle);
        setNotice(null);
      }
    },
  };
}
