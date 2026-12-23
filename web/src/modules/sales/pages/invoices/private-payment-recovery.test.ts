import { webcrypto } from 'node:crypto';
import { beforeEach, expect, it, vi } from 'vitest';
import type { SaveRequest } from '@/shared/api/pending';
import {
  forgetPaymentRecovery,
  loadPaymentRecoveries,
  makePaymentRecovery,
  rememberPaymentRecovery,
  samePaymentRecovery,
} from './private-payment-recovery';

beforeEach(() => vi.stubGlobal('crypto', webcrypto));
const key = '11111111-1111-4111-8111-111111111111';
const request = (kind: 'record' | 'refund' | 'takeBack' = 'record'): SaveRequest => ({
  method: 'post',
  path:
    '/api/sales-orders/{orderId}/invoices/{invoiceId}' +
    (kind === 'record' ? '/payments' : kind === 'refund' ? '/refunds' : '/payments/{paymentId}/reverse'),
  params: { path: { orderId: 12, invoiceId: 5, ...(kind === 'takeBack' ? { paymentId: 8 } : {}) } },
  body: { paymentNo: 'SYNTH-PRIVATE-REF', paidOn: '2026-12-22', ...(kind === 'takeBack' ? {} : { amount: 123.45 }) },
});

it.each(['record', 'refund', 'takeBack'] as const)(
  'stores only opaque actor and exact target metadata for %s',
  async (kind) => {
    const r = await makePaymentRecovery(7, key, request(kind));
    rememberPaymentRecovery(r);
    const serialized = JSON.stringify(sessionStorage);
    expect(serialized).not.toContain('SYNTH-PRIVATE-REF');
    expect(serialized).not.toContain('2026-12-22');
    expect(serialized).not.toContain('123.45');
    expect(await loadPaymentRecoveries(12, 5)).toEqual([r]);
    expect(await makePaymentRecovery(7, key, request(kind))).toEqual(r);
    expect(samePaymentRecovery(r, await makePaymentRecovery(8, key, request(kind)))).toBe(false);
    expect(
      samePaymentRecovery(
        r,
        await makePaymentRecovery(7, key, {
          ...request(kind),
          body: { ...(request(kind).body as object), paymentNo: 'different' },
        }),
      ),
    ).toBe(false);
    forgetPaymentRecovery(r);
    expect(await loadPaymentRecoveries(12, 5)).toEqual([]);
  },
);

it('migrates a previously persisted generic raw write without losing its original key; foreign receipt stays opaque', async () => {
  const old = 'erp.pending.8.sales.invoice.5.payment';
  sessionStorage.setItem(old, JSON.stringify({ key, request: request(), startedAt: '2026-12-22T00:00:00Z' }));
  const rows = await loadPaymentRecoveries(12, 5);
  expect(rows).toEqual([await makePaymentRecovery(8, key, request())]);
  expect(sessionStorage.getItem(old)).toBeNull();
  expect(JSON.stringify(sessionStorage)).not.toContain('SYNTH-PRIVATE-REF');
});

it('uses the exact same SHA-256 on prototype HTTP and preserves the old key while migrating', async () => {
  const old = 'erp.pending.7.sales.invoice.5.payment';
  const value = JSON.stringify({ key, request: request() });
  const expected = await makePaymentRecovery(7, key, request());
  sessionStorage.setItem(old, value);
  vi.stubGlobal('crypto', { getRandomValues: webcrypto.getRandomValues.bind(webcrypto) });
  await expect(loadPaymentRecoveries(12, 5)).resolves.toEqual([expected]);
  expect(sessionStorage.getItem(old)).toBeNull();
  expect(JSON.stringify(sessionStorage)).not.toContain('SYNTH-PRIVATE-REF');
});

it('retains original raw key when scope cannot be verified', async () => {
  const old = 'erp.pending.7.sales.invoice.5.payment';
  const value = JSON.stringify({ key, request: request() });
  sessionStorage.setItem(old, value);
  await expect(loadPaymentRecoveries(13, 5)).rejects.toThrow();
  expect(sessionStorage.getItem(old)).toBe(value);
});

it('preserves distinct legacy actions rather than overwriting either unresolved record', async () => {
  const other = '22222222-2222-4222-8222-222222222222';
  sessionStorage.setItem('erp.pending.7.sales.invoice.5.payment', JSON.stringify({ key, request: request() }));
  sessionStorage.setItem(
    'erp.pending.7.sales.invoice.5.refund',
    JSON.stringify({ key: other, request: request('refund') }),
  );
  const rows = await loadPaymentRecoveries(12, 5);
  expect(rows.map((r) => r.key).sort()).toEqual([key, other]);
  expect(JSON.stringify(sessionStorage)).not.toContain('SYNTH-PRIVATE-REF');
  expect(() => rememberPaymentRecovery(rows[0]!)).toThrow();
});

it('does not silently discard extra legacy request fields while migrating', async () => {
  const old = 'erp.pending.7.sales.invoice.5.payment';
  const value = JSON.stringify({
    key,
    request: { ...request(), body: { ...(request().body as object), additional: 'unknown' } },
  });
  sessionStorage.setItem(old, value);
  await expect(loadPaymentRecoveries(12, 5)).rejects.toThrow();
  expect(sessionStorage.getItem(old)).toBe(value);
});
