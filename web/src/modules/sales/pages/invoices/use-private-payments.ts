import { useCallback, useEffect, useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { api, read, withTimeout } from '@/shared/api/client';
import { readAllPages } from '@/shared/api/all-pages';
import { newKey, type SaveRequest } from '@/shared/api/pending';
import { fieldErrors, toProblem, type Problem } from '@/shared/api/problems';
import type { Save, SaveStatus, TypedSaveRequest } from '@/shared/api/saves';
import { useSession } from '@/shared/api/session';
import { sessionStore } from '@/shared/api/session-store';
import { orderKeys } from '../orders/queries';
import {
  forgetPaymentRecovery,
  loadPaymentRecoveries,
  makePaymentRecovery,
  isReversal,
  paymentRequestBody,
  paymentRequestTarget,
  rememberPaymentRecovery,
  samePaymentRecovery,
  scopedPaymentRequest,
  type PaymentKind,
  type PaymentRecovery,
} from './private-payment-recovery';

type Notice = 'foreign' | 'unsafe' | 'ambiguous' | 'mismatch' | 'verify' | null;
interface State {
  ready: boolean;
  status: SaveStatus;
  kind: PaymentKind | null;
  problem: Problem | null;
  record: PaymentRecovery | null;
  request: SaveRequest | null;
  notice: Notice;
}
const initial: State = {
  ready: false,
  status: 'idle',
  kind: null,
  problem: null,
  record: null,
  request: null,
  notice: null,
};

export type PrivatePaymentSave = Save<unknown> & { reentry: boolean };
type PaymentView = {
  paymentId: number;
  invoiceId: number;
  paymentNo: string;
  paidOn: string;
  amount: number;
  reversesPaymentId?: number | null;
};

export function usePrivatePayments(orderId: number, invoiceId: number, onSaved: () => void) {
  const { user } = useSession();
  const account = user?.userId ?? 0;
  const token = sessionStore.token();
  const client = useQueryClient();
  const [state, setState] = useState<State>(initial);
  const active = useRef(false),
    busy = useRef(false);
  const current = useCallback(() => active.current && token !== null && sessionStore.token() === token, [token]);
  // The authenticated shell remounts with the session. Also check the exact token before all asynchronous UI updates.
  useEffect(() => {
    active.current = true;
    let stopped = false;
    void loadPaymentRecoveries(orderId, invoiceId)
      .then((rows) => {
        if (stopped || sessionStore.token() !== token) return;
        if (rows.length > 1) setState({ ...initial, notice: 'ambiguous' });
        else if (rows[0]?.account !== undefined && rows[0].account !== account)
          setState({ ...initial, notice: 'foreign' });
        else if (rows[0]) setState({ ...initial, ready: true, status: 'pending', kind: rows[0].kind, record: rows[0] });
        else setState({ ...initial, ready: true });
      })
      .catch(() => {
        if (!stopped && sessionStore.token() === token) setState({ ...initial, notice: 'unsafe' });
      });
    return () => {
      stopped = true;
      active.current = false;
    };
  }, [orderId, invoiceId, account, token]);
  const reload = useCallback(async () => {
    const key = orderKeys.one(orderId);
    await client.invalidateQueries({ queryKey: key, refetchType: 'none' });
    await client.refetchQueries({ queryKey: key, type: 'active' }, { throwOnError: true });
  }, [client, orderId]);
  const run = useCallback(
    async (kind: PaymentKind, request: SaveRequest) => {
      if (busy.current || !current() || !state.ready) return;
      busy.current = true;
      let r: PaymentRecovery | undefined;
      let persisted = false;
      try {
        const target = paymentRequestTarget(request);
        if (target.orderId !== orderId || target.invoiceId !== invoiceId || target.kind !== kind)
          throw new Error('Wrong payment scope');
        const old = await loadPaymentRecoveries(orderId, invoiceId);
        if (!current()) return;
        if (old.length > 1) {
          setState({ ...initial, notice: 'ambiguous' });
          return;
        }
        if (old[0] && old[0].account !== account) {
          setState({ ...initial, notice: 'foreign' });
          return;
        }
        const hadPending = !!old[0];
        if (!hadPending && (state.record || state.status === 'pending')) {
          setState({ ...initial, notice: 'unsafe' });
          return;
        }
        r = await makePaymentRecovery(account, old[0]?.key ?? newKey(), request);
        if (!current()) return;
        if (old[0] && !samePaymentRecovery(old[0], r)) {
          setState({ ...state, notice: 'mismatch' });
          return;
        }
        if (!hadPending) rememberPaymentRecovery(r);
        persisted = true;
        setState({ ...initial, ready: true, status: 'saving', kind, record: r, request });
        const pending = (notice: Notice = null) => {
          if (current() && r)
            setState({ ...initial, ready: true, status: 'pending', kind, record: r, request, notice });
        };
        const timeout = withTimeout();
        let response;
        try {
          const body = paymentRequestBody(request);
          const params = { path: { orderId, invoiceId }, header: { 'Idempotency-Key': r.key } };
          const headers = { 'Idempotency-Key': r.key, Authorization: 'Bearer ' + token };
          const signal = timeout.signal;
          // Keep each endpoint and payload compile-time checked; recovery metadata is validated above.
          if (kind === 'takeBack') {
            if (target.paymentId === undefined) throw new Error('Missing reversal target');
            response = await api.POST('/api/sales-orders/{orderId}/invoices/{invoiceId}/payments/{paymentId}/reverse', {
              params: {
                path: { orderId, invoiceId, paymentId: target.paymentId },
                header: { 'Idempotency-Key': r.key },
              },
              body: { paymentNo: body.paymentNo, paidOn: body.paidOn },
              headers,
              signal,
            });
          } else if (kind === 'takeBackRefund') {
            if (target.paymentId === undefined) throw new Error('Missing refund reversal target');
            response = await api.POST('/api/sales-orders/{orderId}/invoices/{invoiceId}/refunds/{refundId}/reverse', {
              params: {
                path: { orderId, invoiceId, refundId: target.paymentId },
                header: { 'Idempotency-Key': r.key },
              },
              body: { paymentNo: body.paymentNo, paidOn: body.paidOn },
              headers,
              signal,
            });
          } else {
            if (body.amount === undefined) throw new Error('Missing payment amount');
            const input = { paymentNo: body.paymentNo, paidOn: body.paidOn, amount: body.amount };
            response =
              kind === 'refund'
                ? await api.POST('/api/sales-orders/{orderId}/invoices/{invoiceId}/refunds', {
                    params,
                    body: input,
                    headers,
                    signal,
                  })
                : await api.POST('/api/sales-orders/{orderId}/invoices/{invoiceId}/payments', {
                    params,
                    body: input,
                    headers,
                    signal,
                  });
          }
        } finally {
          timeout.done();
        }
        if (!current()) return; // retain the opaque receipt for the same account
        if (!response.response.ok) {
          const status = response.response.status;
          const problem = toProblem(status, response.error);
          // The server returns a successful cached reply for an already committed exact key. A definitive
          // validation/business refusal means this attempt did not commit. Authorization/transient/malformed
          // replies and key conflicts do not prove that, so retain the receipt for reconciliation.
          const definitive =
            [400, 404, 409, 422].includes(status) &&
            problem.code !== 'idempotency_key_conflict' &&
            problem.code !== 'error';
          if (!definitive) {
            pending(status >= 400 && status < 500 && ![401, 408, 425, 429].includes(status) ? 'verify' : null);
            return;
          }
          forgetPaymentRecovery(r);
          setState({ ...initial, ready: true, status: 'refused', kind, problem });
          return;
        }
        const data = response.data as { payment?: PaymentView } | PaymentView | undefined;
        const receipt = (
          kind === 'refund' || kind === 'takeBackRefund' ? data : (data as { payment?: PaymentView })?.payment
        ) as PaymentView | undefined;
        const body = paymentRequestBody(request);
        if (
          !receipt ||
          !Number.isSafeInteger(receipt.paymentId) ||
          receipt.paymentId <= 0 ||
          receipt.invoiceId !== invoiceId ||
          receipt.paymentNo !== body.paymentNo ||
          receipt.paidOn !== body.paidOn ||
          (!isReversal(kind) && receipt.amount !== body.amount) ||
          (isReversal(kind) && receipt.reversesPaymentId !== target.paymentId)
        ) {
          pending('verify');
          return;
        }
        // For a reversed refund verify its dedicated receipt as well as the financial history.
        if (kind === 'takeBackRefund') {
          const verified = await read((signal) =>
            api.GET('/api/sales-orders/{orderId}/invoices/{invoiceId}/refunds/{refundId}', {
              params: { path: { orderId, invoiceId, refundId: receipt.paymentId } },
              headers: { Authorization: 'Bearer ' + token },
              signal,
            }),
          );
          if (!current()) return;
          if (
            !verified ||
            verified.paymentId !== receipt.paymentId ||
            verified.invoiceId !== invoiceId ||
            verified.paymentNo !== receipt.paymentNo ||
            verified.paidOn !== receipt.paidOn ||
            verified.amount !== receipt.amount ||
            verified.reversesPaymentId !== target.paymentId
          ) {
            pending('verify');
            return;
          }
        }
        // History checks the exact operation type and its original document relation.
        const rows = await readAllPages((query) => {
          if (!current()) throw new Error('Session changed before receipt verification');
          return read((signal) =>
            api.GET('/api/sales-orders/{orderId}/invoices/{invoiceId}/payments', {
              params: { path: { orderId, invoiceId }, query },
              headers: { Authorization: 'Bearer ' + token },
              signal,
            }),
          );
        });
        if (!current()) return;
        const exact = rows.find((one) => one.paymentId === receipt.paymentId);
        if (
          !exact ||
          exact.invoiceId !== invoiceId ||
          exact.paymentNo !== receipt.paymentNo ||
          exact.paidOn !== receipt.paidOn ||
          exact.amount !== receipt.amount ||
          exact.paymentType !== (kind === 'refund' || kind === 'takeBackRefund' ? 'REFUND' : 'PAYMENT') ||
          (isReversal(kind) ? exact.reversesPaymentId !== target.paymentId : exact.reversesPaymentId != null)
        ) {
          pending('verify');
          return;
        }
        forgetPaymentRecovery(r);
        setState({ ...initial, ready: true, status: 'saved', kind });
        onSaved();
        try {
          await reload();
        } catch {
          if (current()) setState({ ...initial, ready: true, status: 'refreshFailed', kind });
        }
      } catch {
        if (!current()) return;
        if (r && persisted) {
          setState({ ...initial, ready: true, status: 'pending', kind, record: r, request });
        } else setState({ ...initial, notice: 'unsafe' });
      } finally {
        busy.current = false;
      }
    },
    [account, orderId, invoiceId, state, token, current, onSaved, reload],
  );
  const refreshAgain = useCallback(
    async (kind: PaymentKind) => {
      try {
        await reload();
        if (current()) setState({ ...initial, ready: true, status: 'saved', kind });
      } catch {
        if (current()) setState({ ...initial, ready: true, status: 'refreshFailed', kind });
      }
    },
    [current, reload],
  );
  const view = (kind: PaymentKind): PrivatePaymentSave => {
    const applies = state.kind === kind;
    const pending = applies && state.record ? (state.request ?? scopedPaymentRequest(state.record)) : null;
    return {
      status: applies ? state.status : 'idle',
      problem: applies ? state.problem : null,
      fieldErrors: fieldErrors(applies ? state.problem : null),
      pending,
      locked: applies && (state.status === 'saving' || state.status === 'pending'),
      reentry: applies && state.status === 'pending' && state.request === null,
      save: (request: TypedSaveRequest<unknown>) => run(kind, request),
      retry: async () => {
        if (applies && state.request) await run(kind, state.request);
      },
      refresh: () => refreshAgain(kind),
      reset: () => {
        if (applies && state.status !== 'saving' && state.status !== 'pending') setState({ ...initial, ready: true });
      },
    };
  };
  return {
    record: view('record'),
    refund: view('refund'),
    takeBack: view('takeBack'),
    takeBackRefund: view('takeBackRefund'),
    notice: state.notice,
    locked: !state.ready || state.status === 'saving' || state.status === 'pending',
  };
}
