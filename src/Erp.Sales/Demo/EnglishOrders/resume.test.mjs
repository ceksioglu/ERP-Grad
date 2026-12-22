import test from 'node:test';
import assert from 'node:assert/strict';
import { accountIdentity, forgetOrder, rememberOrder, restoreOrder, salesAccessNotice } from './model.js';

function tabStore() {
  const values = new Map();
  return { values, setItem: (k,v) => values.set(k,v), getItem: k => values.get(k) ?? null, removeItem: k => values.delete(k) };
}
const profile = { userId: 7, userName: 'sales', roles: ['Sales'], accessToken: 'never-store-token', password: 'never-store-secret' };

test('reload restores only the verified order reference for the same signed-in account', () => {
  const storage = tabStore();
  rememberOrder(storage, profile, 13);
  assert.deepEqual(JSON.parse([...storage.values.values()][0]), { userId: 7, userName: 'sales', orderId: 13 });
  assert.equal(restoreOrder(storage, null), null);
  assert.equal(restoreOrder(storage, { userId: 7, userName: 'different' }), null);
  assert.equal(restoreOrder(storage, { userId: 8, userName: 'sales' }), null);
  assert.equal(restoreOrder(storage, accountIdentity(profile)), 13);
});

test('stale order and sign-out remove only the targeted selection for that account', () => {
  const storage = tabStore();
  rememberOrder(storage, profile, 13);
  forgetOrder(storage, { userId: 8, userName: 'test' });
  forgetOrder(storage, profile, 2);
  assert.equal(restoreOrder(storage, profile), 13);
  forgetOrder(storage, profile, 13);
  assert.equal(restoreOrder(storage, profile), null);
  rememberOrder(storage, profile, 14);
  forgetOrder(storage, profile);
  assert.equal(restoreOrder(storage, profile), null);
  assert.equal(restoreOrder(null, profile), null);
  rememberOrder(storage, profile, -1);
  assert.equal(restoreOrder(storage, profile), null);
});

test('access notice distinguishes login check, read-only permissions, and missing ERP connection', () => {
  assert.match(salesAccessNotice('checking',true).description, /verified/);
  assert.match(salesAccessNotice('profile-unavailable',true).description, /permissions/);
  assert.equal(salesAccessNotice('profile-unavailable',true).retry, true);
  assert.equal(salesAccessNotice('read-only',true).retry, undefined);
  assert.match(salesAccessNotice('read-only',true).description, /Only Sales and Admin/);
  assert.equal(salesAccessNotice('connection-unavailable',false).retry,false);
  assert.equal(salesAccessNotice('connection-unavailable',true).retry,true);
  assert.equal(salesAccessNotice('ready',true),null);
});
