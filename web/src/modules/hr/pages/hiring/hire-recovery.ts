import type { components } from '@/shared/api/generated/schema';

export type HireRequest = components['schemas']['HireRequest'];
export interface HireReceipt {
  account: number;
  key: string;
  fingerprint: string;
}

// The original HR preview uses this exact format, including field order in the fingerprint.
// It is deliberately shared so a pending hire cannot be silently replaced when switching screens.
const legacyKey = 'erp.hr.hire.pending.v1';
const migratedPrefix = 'erp.hr.hire.pending.v2.';
const rawPattern = /^erp\.pending\.(\d+)\.hr\.employment\.hire$/;
const validKey = /^[a-f0-9]{8}-[a-f0-9]{4}-4[a-f0-9]{3}-[89ab][a-f0-9]{3}-[a-f0-9]{12}$/i;
const validFingerprint = /^[a-f0-9]{64}$/i;

function parseReceipt(value: string): HireReceipt {
  const v = JSON.parse(value) as HireReceipt;
  if (
    !v ||
    !Number.isSafeInteger(v.account) ||
    v.account <= 0 ||
    !validKey.test(v.key) ||
    !validFingerprint.test(v.fingerprint)
  )
    throw new Error('invalid hire receipt');
  return { account: v.account, key: v.key, fingerprint: v.fingerprint };
}

function canonical(request: HireRequest) {
  const { firstName, lastName, hiredOn, email, phone } = request;
  if (
    typeof firstName !== 'string' ||
    typeof lastName !== 'string' ||
    typeof hiredOn !== 'string' ||
    (email != null && typeof email !== 'string') ||
    (phone != null && typeof phone !== 'string')
  ) {
    throw new Error('invalid hire request');
  }
  return JSON.stringify({ firstName, lastName, hiredOn, email: email ?? null, phone: phone ?? null });
}

/** Web Crypto hashes only the normalized hire; raw input is never written to persistent browser storage. */
export async function fingerprint(key: string, request: HireRequest): Promise<string> {
  if (!crypto.subtle) throw new Error('secure crypto unavailable');
  const hash = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(key + ':' + canonical(request)));
  return Array.from(new Uint8Array(hash), (byte) => byte.toString(16).padStart(2, '0')).join('');
}

function same(a: HireReceipt, b: HireReceipt) {
  return a.account === b.account && a.key === b.key && a.fingerprint === b.fingerprint;
}

function keys() {
  return Array.from({ length: sessionStorage.length }, (_, i) => sessionStorage.key(i)).filter(
    (key): key is string => key !== null,
  );
}

function records(): HireReceipt[] {
  const result: HireReceipt[] = [];
  for (const key of keys()) {
    if (key !== legacyKey && !key.startsWith(migratedPrefix)) continue;
    const value = sessionStorage.getItem(key);
    if (value === null) continue;
    const record = parseReceipt(value);
    if (result.some((other) => other.key === record.key && !same(other, record)))
      throw new Error('conflicting receipt');
    if (!result.some((other) => same(other, record))) result.push(record);
  }
  return result;
}

/** Migrate original shared React pending records, including another account's record without showing its values.
 * Preserve every key: if multiple old records exist, keep them separately and block ambiguous recovery.
 */
export async function loadHireReceipts(): Promise<HireReceipt[]> {
  if (!crypto.subtle) throw new Error('secure crypto unavailable');
  for (const key of keys()) {
    const actor = rawPattern.exec(key)?.[1];
    if (!actor) continue;
    const value = sessionStorage.getItem(key);
    if (value === null) continue;
    const old = JSON.parse(value) as { key: string; request: { path: string; method: string; body: HireRequest } };
    const account = Number(actor);
    if (
      !Number.isSafeInteger(account) ||
      account <= 0 ||
      !validKey.test(old?.key) ||
      old.request?.path !== '/api/hr/employments' ||
      old.request?.method !== 'post' ||
      !old.request.body
    ) {
      throw new Error('invalid old hire receipt');
    }
    const record = { account, key: old.key, fingerprint: await fingerprint(old.key, old.request.body) };
    if (sessionStorage.getItem(key) !== value) {
      if (sessionStorage.getItem(key) === null && records().some((other) => same(other, record))) continue;
      throw new Error('hire receipt changed during migration');
    }
    const current = records();
    if (current.some((other) => other.key === record.key && !same(other, record)))
      throw new Error('conflicting receipt');
    if (!current.some((other) => same(other, record))) {
      const target =
        sessionStorage.getItem(legacyKey) === null ? legacyKey : migratedPrefix + record.account + '.' + record.key;
      sessionStorage.setItem(target, JSON.stringify(record));
      if (!same(parseReceipt(sessionStorage.getItem(target)!), record)) throw new Error('hire migration failed');
    }
    sessionStorage.removeItem(key);
  }
  return records();
}

export function rememberHire(record: HireReceipt) {
  if (records().length || keys().some((key) => rawPattern.test(key))) throw new Error('a hire is already pending');
  sessionStorage.setItem(legacyKey, JSON.stringify(record));
  if (!same(parseReceipt(sessionStorage.getItem(legacyKey)!), record)) throw new Error('hire receipt not saved');
}

/** Never remove another hire or another account's record, even after a late answer. */
export function forgetHire(record: HireReceipt) {
  for (const key of keys()) {
    if (key !== legacyKey && !key.startsWith(migratedPrefix)) continue;
    const value = sessionStorage.getItem(key);
    if (value !== null && same(parseReceipt(value), record)) sessionStorage.removeItem(key);
  }
}
