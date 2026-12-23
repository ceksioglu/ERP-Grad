import type { SaveRequest } from '@/shared/api/pending';
import { sha256Hex } from '@/shared/api/request-fingerprint';

export type PaymentKind = 'record' | 'refund' | 'takeBack' | 'takeBackRefund';

export const isReversal = (kind: PaymentKind) => kind === 'takeBack' || kind === 'takeBackRefund';

export interface PaymentRecovery {
  account: number;
  orderId: number;
  invoiceId: number;
  kind: PaymentKind;
  paymentId?: number;
  key: string;
  fingerprint: string;
}

const prefix = 'erp.sales.payment.pending.v1.';
const raw = /^erp\.pending\.(\d+)\.sales\.invoice\.(\d+)\.(payment|refund|payment-take-back)$/;
const uuid = /^[a-f0-9]{8}-[a-f0-9]{4}-4[a-f0-9]{3}-[89ab][a-f0-9]{3}-[a-f0-9]{12}$/i;
const fp = /^[a-f0-9]{64}$/i;
const positive = (n: unknown): n is number => typeof n === 'number' && Number.isSafeInteger(n) && n > 0;
const keys = () =>
  Array.from({ length: sessionStorage.length }, (_, index) => sessionStorage.key(index)).filter(
    (key): key is string => key !== null,
  );
const storageKey = (record: PaymentRecovery) => prefix + record.invoiceId + '.' + record.account + '.' + record.key;

export function paymentRequestTarget(request: SaveRequest) {
  const { path, method, params } = request;
  const { orderId, invoiceId, paymentId, refundId } = params?.path ?? {};
  const base = '/api/sales-orders/{orderId}/invoices/{invoiceId}';
  const kind =
    path === base + '/payments'
      ? 'record'
      : path === base + '/refunds'
        ? 'refund'
        : path === base + '/payments/{paymentId}/reverse'
          ? 'takeBack'
          : path === base + '/refunds/{refundId}/reverse'
            ? 'takeBackRefund'
            : null;
  if (
    method !== 'post' ||
    !kind ||
    !positive(orderId) ||
    !positive(invoiceId) ||
    (kind === 'takeBack' ? !positive(paymentId) : paymentId !== undefined) ||
    (kind === 'takeBackRefund' ? !positive(refundId) : refundId !== undefined) ||
    params?.query !== undefined ||
    Object.keys(params?.path ?? {})
      .sort()
      .join(',') !==
      (kind === 'takeBack'
        ? 'invoiceId,orderId,paymentId'
        : kind === 'takeBackRefund'
          ? 'invoiceId,orderId,refundId'
          : 'invoiceId,orderId')
  ) {
    throw new Error('Invalid payment recovery target');
  }
  return {
    kind,
    orderId,
    invoiceId,
    ...(isReversal(kind) ? { paymentId: (kind === 'takeBack' ? paymentId : refundId) as number } : {}),
  } as const;
}

export function paymentRequestBody(request: SaveRequest) {
  const target = paymentRequestTarget(request);
  const body = request.body as { paymentNo?: unknown; paidOn?: unknown; amount?: unknown } | undefined;
  if (
    !body ||
    typeof body.paymentNo !== 'string' ||
    !body.paymentNo.trim() ||
    Object.keys(body).sort().join(',') !== (isReversal(target.kind) ? 'paidOn,paymentNo' : 'amount,paidOn,paymentNo') ||
    typeof body.paidOn !== 'string' ||
    !/^\d{4}-\d{2}-\d{2}$/.test(body.paidOn) ||
    (!isReversal(target.kind) &&
      (typeof body.amount !== 'number' || !Number.isFinite(body.amount) || body.amount <= 0)) ||
    (isReversal(target.kind) && body.amount !== undefined)
  )
    throw new Error('Invalid payment recovery body');
  return {
    paymentNo: body.paymentNo,
    paidOn: body.paidOn,
    ...(isReversal(target.kind) ? {} : { amount: body.amount as number }),
  };
}

export async function makePaymentRecovery(
  account: number,
  key: string,
  request: SaveRequest,
): Promise<PaymentRecovery> {
  if (!positive(account) || !uuid.test(key)) throw new Error('Secure payment recovery unavailable');
  const target = paymentRequestTarget(request);
  const body = paymentRequestBody(request);
  // Bind account and action/target as well as exact request values. Never put the raw body in storage.
  const fingerprint = await sha256Hex(
    new TextEncoder().encode(key + ':' + JSON.stringify({ account, ...target, body })),
  );
  return { account, ...target, key, fingerprint };
}

function parse(value: string): PaymentRecovery {
  const r = JSON.parse(value) as PaymentRecovery;
  if (
    !r ||
    !positive(r.account) ||
    !positive(r.orderId) ||
    !positive(r.invoiceId) ||
    !['record', 'refund', 'takeBack', 'takeBackRefund'].includes(r.kind) ||
    (isReversal(r.kind) ? !positive(r.paymentId) : r.paymentId !== undefined) ||
    !uuid.test(r.key) ||
    !fp.test(r.fingerprint)
  )
    throw new Error('Invalid payment recovery record');
  return {
    account: r.account,
    orderId: r.orderId,
    invoiceId: r.invoiceId,
    kind: r.kind,
    ...(r.paymentId === undefined ? {} : { paymentId: r.paymentId }),
    key: r.key,
    fingerprint: r.fingerprint,
  };
}

export function samePaymentRecovery(a: PaymentRecovery, b: PaymentRecovery): boolean {
  return (
    a.account === b.account &&
    a.orderId === b.orderId &&
    a.invoiceId === b.invoiceId &&
    a.kind === b.kind &&
    a.paymentId === b.paymentId &&
    a.key === b.key &&
    a.fingerprint === b.fingerprint
  );
}

function records(invoiceId: number): PaymentRecovery[] {
  return keys()
    .filter((key) => key.startsWith(prefix + invoiceId + '.'))
    .map((key) => {
      const r = parse(sessionStorage.getItem(key)!);
      if (r.invoiceId !== invoiceId || storageKey(r) !== key) throw new Error('Invalid payment recovery namespace');
      return r;
    });
}

/** Upgrade only recognized old generic payment/refund/reversal records for this invoice, preserving every key. */
export async function loadPaymentRecoveries(orderId: number, invoiceId: number): Promise<PaymentRecovery[]> {
  for (const key of keys()) {
    const match = raw.exec(key);
    if (!match || Number(match[2]) !== invoiceId) continue;
    const value = sessionStorage.getItem(key);
    if (value === null) continue;
    const old = JSON.parse(value) as { key: string; request: SaveRequest };
    const r = await makePaymentRecovery(Number(match[1]), old.key, old.request);
    const expected = match[3] === 'payment' ? 'record' : match[3] === 'refund' ? 'refund' : 'takeBack';
    if (r.orderId !== orderId || r.invoiceId !== invoiceId || r.kind !== expected)
      throw new Error('Wrong payment recovery scope');
    if (sessionStorage.getItem(key) !== value) {
      if (sessionStorage.getItem(key) === null && records(invoiceId).some((other) => samePaymentRecovery(other, r)))
        continue;
      throw new Error('Payment record changed during migration');
    }
    const dest = storageKey(r);
    const existing = sessionStorage.getItem(dest);
    if (existing !== null && !samePaymentRecovery(parse(existing), r))
      throw new Error('Conflicting payment recovery record');
    sessionStorage.setItem(dest, JSON.stringify(r));
    if (!samePaymentRecovery(parse(sessionStorage.getItem(dest)!), r)) throw new Error('Payment migration failed');
    sessionStorage.removeItem(key);
  }
  const found = records(invoiceId);
  if (found.some((r) => r.orderId !== orderId)) throw new Error('Wrong order scope');
  return found;
}

export function rememberPaymentRecovery(r: PaymentRecovery) {
  if (records(r.invoiceId).length || keys().some((key) => Number(raw.exec(key)?.[2]) === r.invoiceId))
    throw new Error('Payment already pending');
  sessionStorage.setItem(storageKey(r), JSON.stringify(r));
  if (!samePaymentRecovery(parse(sessionStorage.getItem(storageKey(r))!), r))
    throw new Error('Payment receipt not saved');
}

export function forgetPaymentRecovery(r: PaymentRecovery) {
  const key = storageKey(r),
    value = sessionStorage.getItem(key);
  if (value !== null && samePaymentRecovery(parse(value), r)) sessionStorage.removeItem(key);
}

export function scopedPaymentRequest(r: PaymentRecovery): SaveRequest {
  const base = '/api/sales-orders/{orderId}/invoices/{invoiceId}';
  return {
    method: 'post',
    path:
      base +
      (r.kind === 'record'
        ? '/payments'
        : r.kind === 'refund'
          ? '/refunds'
          : r.kind === 'takeBackRefund'
            ? '/refunds/{refundId}/reverse'
            : '/payments/{paymentId}/reverse'),
    params: {
      path: {
        orderId: r.orderId,
        invoiceId: r.invoiceId,
        ...(r.paymentId === undefined
          ? {}
          : r.kind === 'takeBackRefund'
            ? { refundId: r.paymentId }
            : { paymentId: r.paymentId }),
      },
    },
  };
}
