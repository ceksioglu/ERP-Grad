// Tests for the goods receipt screen. Run with: node --test src/Erp.Purchasing/Demo/GoodsReceipts.test.mjs
// The page's script runs in a small fake DOM, with fetch answered by each test.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { createContext, runInContext } from 'node:vm';

const html = readFileSync(new URL('./GoodsReceipts.html', import.meta.url), 'utf8');
const script = html.match(/<script>([\s\S]*?)<\/script>/)[1];

class Element {
  constructor(tag = 'div') {
    Object.assign(this, {tag, value: '', disabled: false, hidden: false, textContent: '', className: '', dataset: {}, children: [], listeners: {}, min: '', max: ''});
  }
  addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
  async fire(type) { for (const fn of this.listeners[type] ?? []) await fn({preventDefault() {}}); }
  append(...children) { this.children.push(...children); }
  add(option) { this.children.push(option); }
  replaceChildren(...children) { this.children = children; }
  get options() { return this.children; }
  all() { return this.children.flatMap(c => c instanceof Element ? [c, ...c.all()] : []); }
  querySelectorAll(selector) { return this.all().filter(e => selector.startsWith('.') ? e.className === selector.slice(1) : e.tag === selector); }
  querySelector(selector) { return this.querySelectorAll(selector)[0] ?? null; }
}

function screen(fetch, storage = new Map(), timers = new Map()) {
  const nodes = new Map();
  let lastTimer = 0;
  const node = id => { if (!nodes.has(id)) nodes.set(id, new Element(id)); return nodes.get(id); };
  node('login-panel').append(new Element('p'));
  const ctx = createContext({
    fetch, Headers, URLSearchParams, Date, Number, JSON, Promise,
    crypto: {randomUUID: (() => { let n = 0; return () => `key-${++n}`; })()},
    sessionStorage: {getItem: k => storage.get(k) ?? null, setItem: (k, v) => storage.set(k, v), removeItem: k => storage.delete(k)},
    AbortController,
    setTimeout: (fn, ms) => { timers.set(++lastTimer, {fn, ms}); return lastTimer; },
    clearTimeout: id => timers.delete(id),
    Option: class extends Element { constructor(text, value) { super('option'); this.text = text; this.value = String(value); } },
    document: {getElementById: node, createElement: tag => new Element(tag)},
  });
  runInContext(script, ctx);
  return {node, run: code => runInContext(code, ctx), timers, storage};
}

const json = data => ({ok: true, status: 200, json: async () => data});
const orderWith = (orderId, itemCode) => ({
  orderId, orderNo: `PO-${orderId}`, supplierName: 'Supplier', orderedOn: '2026-12-01', expectedOn: '2026-12-20',
  lines: [{orderLineId: orderId * 10, lineNo: 1, itemCode, itemName: itemCode, quantity: 10, receivedQuantity: 0, openQuantity: 10}],
});

function fillHeader(s) {
  s.node('location').value = '1';
  s.node('delivery-note').value = 'IRS-1';
  s.node('received-on').value = '2026-12-13';
}

test('a slow answer for an earlier order never shows under a later choice, and Save waits for the chosen order', async () => {
  const answers = {};
  const s = screen(path => new Promise(resolve => { answers[path] = resolve; }));
  fillHeader(s);

  s.node('order').value = '1';
  const first = s.node('order').fire('change');
  s.node('order').value = '2';
  const second = s.node('order').fire('change');
  assert.equal(s.node('save').disabled, true); // nothing loaded yet

  answers['/api/purchase-orders/2'](json(orderWith(2, 'NEW-ITEM')));
  await second;
  answers['/api/purchase-orders/1'](json(orderWith(1, 'OLD-ITEM'))); // the earlier choice answers last
  await first;

  const rows = s.node('lines').children;
  assert.equal(rows.length, 1);
  assert.equal(rows[0].dataset.orderLineId, 20);
  assert.equal(s.run('order.orderId'), 2);
  assert.equal(s.node('save').disabled, false);
});

test('Save stays disabled while the chosen order is loading', async () => {
  let answer;
  const s = screen(() => new Promise(resolve => { answer = resolve; }));
  fillHeader(s);
  s.node('order').value = '3';
  const loading = s.node('order').fire('change');
  await s.node('delivery-note').fire('input');
  assert.equal(s.node('save').disabled, true);
  answer(json(orderWith(3, 'ITEM')));
  await loading;
  assert.equal(s.node('save').disabled, false);
});

test('editing while a receipt saves keeps Save disabled, and a lost answer is retried with the same values and key', async () => {
  const posts = [];
  let finishFirst;
  const s = screen((path, options) => {
    if (path === '/api/purchase-orders/4') return Promise.resolve(json(orderWith(4, 'ITEM')));
    if (path.endsWith('/receipts')) {
      posts.push({key: options.headers.get('Idempotency-Key'), body: options.body});
      if (posts.length === 1) return new Promise((_, reject) => { finishFirst = reject; });
      return Promise.resolve(json({receiptId: 9, receiptNo: 'GR-9', orderNo: 'PO-4', orderStatusLabel: 'Approved', lines: []}));
    }
    return Promise.resolve(json(path.includes('report') ? [] : {items: []}));
  });
  fillHeader(s);
  s.node('order').value = '4';
  await s.node('order').fire('change');
  assert.equal(s.node('save').disabled, false);

  const saving = s.node('receipt-form').fire('submit');
  assert.equal(s.node('save').disabled, true);
  s.node('delivery-note').value = 'IRS-CHANGED';
  await s.node('delivery-note').fire('input');
  const accepted = s.node('lines').querySelector('.accepted');
  accepted.value = '1';
  await accepted.fire('input');
  assert.equal(s.node('save').disabled, true); // still saving
  assert.equal(s.node('delivery-note').disabled, true);
  assert.equal(accepted.disabled, true);

  finishFirst(new TypeError('network down')); // the answer is lost
  await saving;
  assert.equal(s.node('save').disabled, true);
  assert.equal(s.node('retry').hidden, false);
  assert.equal(s.node('delivery-note').disabled, true); // the values sent stay as they were

  await s.node('retry').fire('click');
  assert.equal(posts.length, 2);
  assert.deepEqual(posts[1], posts[0]);
  assert.equal(JSON.parse(posts[0].body).deliveryNoteNo, 'IRS-1');
  assert.equal(JSON.parse(posts[0].body).lines[0].acceptedQuantity, 10);
  assert.equal(s.node('retry').hidden, true);
  assert.match(s.node('notice').textContent, /Posted GR-9/);
});

const failed = (status, title = 'Failed') => ({ok: false, status, json: async () => ({title})});

test('a late error for an earlier order is ignored', async () => {
  const answers = {};
  const s = screen(path => new Promise(resolve => { answers[path] = resolve; }));
  fillHeader(s);
  s.node('order').value = '1';
  const first = s.node('order').fire('change');
  s.node('order').value = '2';
  const second = s.node('order').fire('change');
  answers['/api/purchase-orders/2'](json(orderWith(2, 'NEW-ITEM')));
  await second;
  answers['/api/purchase-orders/1'](failed(500, 'Order 1 failed')); // the earlier choice fails, late
  await first;

  assert.equal(s.node('notice').textContent, '');
  assert.equal(s.node('lines').children[0].dataset.orderLineId, 20);
  assert.equal(s.node('save').disabled, false);
});

for (const status of [500, 502, 503, 504]) {
  test(`an ambiguous ${status} keeps Retry with the original values and key`, async () => {
    const posts = [];
    const s = screen((path, options) => {
      if (path === '/api/purchase-orders/4') return Promise.resolve(json(orderWith(4, 'ITEM')));
      if (path.endsWith('/receipts')) {
        posts.push({key: options.headers.get('Idempotency-Key'), body: options.body});
        return Promise.resolve(posts.length === 1 ? failed(status, 'Service Unavailable')
          : json({receiptId: 9, receiptNo: 'GR-9', orderNo: 'PO-4', orderStatusLabel: 'Approved', lines: []}));
      }
      return Promise.resolve(json(path.includes('report') ? [] : {items: []}));
    });
    fillHeader(s);
    s.node('order').value = '4';
    await s.node('order').fire('change');

    await s.node('receipt-form').fire('submit');
    assert.equal(s.node('retry').hidden, false);
    assert.equal(s.node('save').disabled, true);
    assert.equal(s.node('delivery-note').disabled, true);
    assert.match(s.node('notice').textContent, new RegExp(`${status}.*may or may not be posted`));

    await s.node('retry').fire('click');
    assert.equal(posts.length, 2);
    assert.deepEqual(posts[1], posts[0]);
    assert.match(s.node('notice').textContent, /Posted GR-9/);
  });
}

test('a refused receipt (409) is not retried: the form opens again for a correction', async () => {
  const s = screen((path) => {
    if (path === '/api/purchase-orders/4') return Promise.resolve(json(orderWith(4, 'ITEM')));
    if (path.endsWith('/receipts')) return Promise.resolve(failed(409, 'No more can be accepted than was ordered on the line.'));
    return Promise.resolve(json({items: []}));
  });
  fillHeader(s);
  s.node('order').value = '4';
  await s.node('order').fire('change');
  await s.node('receipt-form').fire('submit');
  assert.equal(s.node('retry').hidden, true);
  assert.equal(s.node('delivery-note').disabled, false);
  assert.match(s.node('notice').textContent, /No more can be accepted/);
});

test('when the refresh after a posted receipt fails, the confirmation stays and Refresh never posts again', async () => {
  let posts = 0, listsFail = true;
  const s = screen((path) => {
    if (path === '/api/purchase-orders/4') return Promise.resolve(json(orderWith(4, 'ITEM')));
    if (path.endsWith('/receipts')) {
      posts++;
      return Promise.resolve(json({receiptId: 9, receiptNo: 'GR-9', orderNo: 'PO-4', orderStatusLabel: 'Approved',
        lines: [{itemCode: 'ITEM', acceptedQuantity: 10, rejectedQuantity: 0, movementId: 77}]}));
    }
    if (listsFail) return Promise.resolve(failed(500, 'Database busy'));
    return Promise.resolve(json(path.includes('report') ? [{receiptId: 9}] : {items: [{orderId: 4, orderNo: 'PO-4', supplierName: 'S', statusLabel: 'Approved'}]}));
  });
  fillHeader(s);
  s.node('order').value = '4';
  await s.node('order').fire('change');

  await s.node('receipt-form').fire('submit');
  assert.equal(posts, 1);
  assert.equal(s.node('saved').hidden, false);
  assert.match(s.node('saved').children[0].textContent, /Receipt ID 9/);
  assert.match(s.node('notice').textContent, /Posted GR-9.*Couldn't refresh/);
  assert.equal(s.node('refresh').hidden, false);
  assert.equal(s.node('retry').hidden, true);

  listsFail = false;
  await s.node('refresh').fire('click');
  assert.equal(posts, 1); // refreshing never posts
  assert.equal(s.node('refresh').hidden, true);
  assert.equal(s.node('saved').hidden, false);
  assert.match(s.node('notice').textContent, /^Posted GR-9/);
});

// fetch that never answers until its signal aborts, like a request that hangs
const hang = signal => new Promise((_, reject) => signal.addEventListener('abort', () => reject(new Error('aborted')), {once: true}));
// The account a token belongs to: login hands out "token:<user name>"; any other token is an unnamed account.
const whoHas = auth => auth?.startsWith('Bearer token:') ? auth.slice('Bearer token:'.length) : '';
const receiptsServer = (posts, firstPost) => (path, options) => {
  if (path === '/api/auth/login') return Promise.resolve(json({accessToken: `token:${JSON.parse(options.body).userName}`}));
  if (path === '/api/auth/me') return Promise.resolve(json({userName: whoHas(options.headers.get('Authorization'))}));
  if (path === '/api/purchase-orders/4') return Promise.resolve(json(orderWith(4, 'ITEM')));
  if (path.endsWith('/receipts')) {
    posts.push({key: options.headers.get('Idempotency-Key'), body: options.body, auth: options.headers.get('Authorization')});
    if (posts.length === 1) return firstPost(options);
    return Promise.resolve(json({receiptId: 9, receiptNo: 'GR-9', orderNo: 'PO-4', orderStatusLabel: 'Approved', lines: []}));
  }
  return Promise.resolve(json(path.includes('report') ? [] : {items: []}));
};

async function readyToPost(s) {
  s.run('token = "old-token"');
  fillHeader(s);
  s.node('order').value = '4';
  await s.node('order').fire('change');
}

test('a save with no answer within 20 seconds keeps Retry with the original values and key', async () => {
  const posts = [];
  const s = screen(receiptsServer(posts, options => hang(options.signal)));
  await readyToPost(s);

  const saving = s.node('receipt-form').fire('submit');
  await new Promise(r => setImmediate(r));
  const timeout = [...s.timers.values()].find(t => t.ms === 20000);
  assert.ok(timeout, 'the request has a 20 second timeout');
  timeout.fn();
  await saving;

  assert.equal(s.node('retry').hidden, false);
  assert.equal(s.node('save').disabled, true);
  assert.match(s.node('notice').textContent, /No answer from the server/);
  await s.node('retry').fire('click');
  assert.deepEqual([posts[1].key, posts[1].body], [posts[0].key, posts[0].body]);
  assert.match(s.node('notice').textContent, /Posted GR-9/);
});

test('a session that expires during the save keeps the receipt; after signing in again Retry sends the same key', async () => {
  const posts = [];
  const s = screen(receiptsServer(posts, () => Promise.resolve(failed(401, 'Unauthorized'))));
  await readyToPost(s);

  await s.node('receipt-form').fire('submit');
  assert.equal(s.node('entry').hidden, true); // signed out
  assert.match(s.node('login-panel').children[0].textContent, /Retry sends the same receipt/);

  s.node('password').value = 'secret';
  await s.node('login').fire('submit');
  assert.equal(s.node('retry').hidden, false);
  assert.equal(s.node('save').disabled, true);
  assert.match(s.node('notice').textContent, /still unconfirmed/);
  await s.node('retry').fire('click');
  assert.equal(posts.length, 2);
  assert.deepEqual([posts[1].key, posts[1].body], [posts[0].key, posts[0].body]);
  assert.equal(posts[1].auth, 'Bearer token:');
  assert.match(s.node('notice').textContent, /Posted GR-9/);
  assert.equal(s.storage.has('erp.purchasing.goods-receipt.pending'), false);
});

test('an unconfirmed receipt survives a reload: the new page retries it with the same key', async () => {
  const posts = [];
  const storage = new Map();
  const first = screen(receiptsServer(posts, () => Promise.resolve(failed(503, 'Service Unavailable'))), storage);
  await readyToPost(first);
  await first.node('receipt-form').fire('submit');
  assert.equal(first.node('retry').hidden, false);

  const reloaded = screen(receiptsServer(posts, () => assert.fail('only one first post')), storage);
  reloaded.node('password').value = 'secret';
  await reloaded.node('login').fire('submit');
  assert.equal(reloaded.node('retry').hidden, false);
  assert.equal(reloaded.node('delivery-note').disabled, true);
  await reloaded.node('retry').fire('click');
  assert.equal(posts.length, 2);
  assert.deepEqual([posts[1].key, posts[1].body], [posts[0].key, posts[0].body]);
  assert.match(reloaded.node('notice').textContent, /Posted GR-9/);
});

test('a response whose body never finishes counts as no answer: Retry comes back with the same key', async () => {
  const posts = [];
  const s = screen(receiptsServer(posts, () => Promise.resolve({ok: true, status: 201, json: () => new Promise(() => {})})));
  await readyToPost(s);

  const saving = s.node('receipt-form').fire('submit');
  await new Promise(r => setImmediate(r));
  assert.equal(s.node('save').disabled, true);
  const timeout = [...s.timers.values()].find(t => t.ms === 20000);
  assert.ok(timeout, 'the timeout is still running while the body is read');
  timeout.fn();
  await saving;

  assert.equal(s.node('retry').hidden, false);
  assert.match(s.node('notice').textContent, /No answer from the server/);
  await s.node('retry').fire('click');
  assert.deepEqual([posts[1].key, posts[1].body], [posts[0].key, posts[0].body]);
  assert.match(s.node('notice').textContent, /Posted GR-9/);
});

test('a late error from an earlier report filter never replaces the current report message', async () => {
  const answers = [];
  const s = screen(() => new Promise(resolve => answers.push(resolve)));
  s.node('report-receipt').value = '1';
  const first = s.node('run-report').fire('click');
  s.node('report-receipt').value = '2';
  const second = s.node('run-report').fire('click');
  await Promise.all([first, second]);
  answers[1](json([{receiptId: 2}]));
  await new Promise(r => setImmediate(r));
  answers[0](failed(500, 'Report 1 failed')); // the earlier filter fails, late
  await new Promise(r => setImmediate(r));

  assert.equal(s.node('report-notice').textContent, '1 receipt line.');
  assert.equal(s.node('report-notice').dataset.error, 'false');
  assert.equal(s.node('report-rows').children.length, 1);
});

test('a reload while the first save is still in flight keeps the receipt for Retry with the same key', async () => {
  const posts = [];
  const storage = new Map();
  const first = screen(receiptsServer(posts, () => new Promise(() => {})), storage); // the page goes away before any answer
  await readyToPost(first);
  first.node('receipt-form').fire('submit');
  await new Promise(r => setImmediate(r));
  assert.equal(posts.length, 1);

  const reloaded = screen(receiptsServer(posts, () => assert.fail('only one first post')), storage);
  reloaded.node('password').value = 'secret';
  await reloaded.node('login').fire('submit');
  assert.equal(reloaded.node('retry').hidden, false);
  assert.match(reloaded.node('notice').textContent, /still unconfirmed/);
  await reloaded.node('retry').fire('click');
  assert.equal(posts.length, 2);
  assert.deepEqual([posts[1].key, posts[1].body], [posts[0].key, posts[0].body]);
  assert.match(reloaded.node('notice').textContent, /Posted GR-9/);
});

test('an unconfirmed receipt comes back only for the user who sent it', async () => {
  const posts = [];
  const storage = new Map();
  const s = screen(receiptsServer(posts, () => Promise.resolve(failed(401, 'Unauthorized'))), storage);
  s.node('username').value = 'Ayse';
  await s.node('login').fire('submit');
  await readyToPost(s);
  await s.node('receipt-form').fire('submit'); // the session ends: signed out with the receipt unconfirmed
  assert.equal(s.node('entry').hidden, true);

  s.node('username').value = 'mehmet';
  await s.node('login').fire('submit');
  assert.equal(s.node('retry').hidden, true); // someone else: nothing to retry, the form is theirs
  assert.equal(s.node('delivery-note').disabled, false);
  assert.doesNotMatch(s.node('notice').textContent, /unconfirmed/);
  s.run('signOut()');

  s.node('username').value = 'ayse ';
  await s.node('login').fire('submit');
  assert.equal(s.node('retry').hidden, false);
  await s.node('retry').fire('click');
  assert.equal(posts.length, 2);
  assert.deepEqual([posts[1].key, posts[1].body], [posts[0].key, posts[0].body]);
  assert.match(s.node('notice').textContent, /Posted GR-9/);
});

for (const [name, unreadable] of [
  ['a body that is not JSON', {ok: true, status: 201, json: async () => { throw new SyntaxError('Unexpected token <'); }}],
  ['an empty body', {ok: true, status: 201, json: async () => null}],
  ['a body without the receipt', {ok: true, status: 201, json: async () => ({title: 'Created'})}],
]) {
  test(`a 201 with ${name} keeps the original request and key until the receipt is confirmed`, async () => {
    const posts = [];
    const s = screen(receiptsServer(posts, () => Promise.resolve(unreadable)));
    await readyToPost(s);

    await s.node('receipt-form').fire('submit');
    assert.equal(posts.length, 1);
    assert.equal(s.node('retry').hidden, false);
    assert.equal(s.node('save').disabled, true); // no second save with a new key
    assert.equal(s.node('delivery-note').disabled, true);
    assert.match(s.node('notice').textContent, /accepted the receipt, but its answer couldn't be read/);
    assert.ok(s.storage.has('erp.purchasing.goods-receipt.pending'));

    await s.node('retry').fire('click');
    assert.equal(posts.length, 2);
    assert.deepEqual([posts[1].key, posts[1].body], [posts[0].key, posts[0].body]);
    assert.match(s.node('notice').textContent, /Posted GR-9/);
    assert.equal(s.storage.has('erp.purchasing.goods-receipt.pending'), false);
  });
}

test('after a reload the locked form shows exactly what Retry will send', async () => {
  const posts = [];
  const storage = new Map();
  const first = screen(receiptsServer(posts, () => new Promise(() => {})), storage);
  await readyToPost(first);
  first.node('delivery-note').value = 'IRS-RELOAD';
  const accepted = first.node('lines').querySelector('.accepted');
  accepted.value = '4';
  await accepted.fire('input');
  first.node('receipt-form').fire('submit');
  await new Promise(r => setImmediate(r));

  storage.set('erp.purchasing.token', 'old-token');
  const reloaded = screen(receiptsServer(posts, () => assert.fail('only one first post')), storage);
  await new Promise(r => setTimeout(r, 20));
  assert.equal(reloaded.node('retry').hidden, false);
  assert.equal(reloaded.node('delivery-note').value, 'IRS-RELOAD');
  assert.equal(reloaded.node('location').value, '1');
  assert.equal(reloaded.node('lines').querySelector('.accepted').value, '4');
  assert.equal(reloaded.node('delivery-note').disabled, true);
  assert.match(reloaded.node('notice').textContent, /IRS-RELOAD.*accepted 4, rejected 0.*Retry sends exactly this/);
});

test('signing in as another account on another screen never hands over an unconfirmed receipt', async () => {
  const posts = [];
  const storage = new Map();
  const s = screen(receiptsServer(posts, () => Promise.resolve(failed(503, 'Service Unavailable'))), storage);
  s.node('username').value = 'purchasing';
  await s.node('login').fire('submit');
  fillHeader(s);
  s.node('order').value = '4';
  await s.node('order').fire('change');
  await s.node('receipt-form').fire('submit');
  assert.equal(s.node('retry').hidden, false);

  // The Orders screen shares the token: sign out there and sign in as admin, then open Goods receipts.
  storage.set('erp.purchasing.token', 'token:admin');
  const asAdmin = screen(receiptsServer(posts, () => assert.fail('admin must not retry')), storage);
  await new Promise(r => setTimeout(r, 20));
  assert.equal(asAdmin.node('retry').hidden, true);
  assert.equal(asAdmin.node('delivery-note').disabled, false);
  assert.doesNotMatch(asAdmin.node('notice').textContent, /unconfirmed/);
  assert.equal(posts.length, 1);

  storage.set('erp.purchasing.token', 'token:purchasing'); // purchasing signs in again
  const back = screen(receiptsServer(posts, () => assert.fail('only one first post')), storage);
  await new Promise(r => setTimeout(r, 20));
  assert.equal(back.node('retry').hidden, false);
  await back.node('retry').fire('click');
  assert.equal(posts.length, 2);
  assert.deepEqual([posts[1].key, posts[1].body], [posts[0].key, posts[0].body]);
  assert.equal(posts[1].auth, 'Bearer token:purchasing');
});

test('a list that fails while the page opens keeps the session and says so', async () => {
  const storage = new Map([['erp.purchasing.token', 'token:purchasing']]);
  const s = screen(path => Promise.resolve(path === '/api/auth/me' ? json({userName: 'purchasing'})
    : path.startsWith('/api/stock-locations') ? failed(503, 'Service Unavailable') : json(path.includes('report') ? [] : {items: []})), storage);
  await new Promise(r => setTimeout(r, 20));
  assert.equal(storage.get('erp.purchasing.token'), 'token:purchasing');
  assert.equal(s.node('entry').hidden, false);
  assert.match(s.node('notice').textContent, /Couldn't load the page \(Service Unavailable\).*still signed in/);
});

// Session boundaries: nothing of one account stays on the screen, in memory or in a late answer for the next one.

const reportRow = {receiptId: 9, receiptNo: 'GR-9', receivedOn: '2026-12-13', orderNo: 'PO-4', orderStatusLabel: 'Approved',
  supplierName: 'Supplier', locationCode: 'WH-1', deliveryNoteNo: 'IRS-1', lineNo: 1, itemCode: 'ITEM', acceptedQuantity: 10,
  rejectedQuantity: 0, rejectionReason: null, stockQuantityPosted: 10, movementId: 1, billedQuantity: 0, returnedQuantity: 0, receivedBy: 'ayse'};

async function signIn(s, name) {
  s.node('username').value = name;
  await s.node('login').fire('submit');
}

test('signing out clears the receipt details, the form and the report of the account that leaves', async () => {
  const posts = [];
  const server = receiptsServer(posts, () => Promise.resolve(json({receiptId: 9, receiptNo: 'GR-9', orderNo: 'PO-4', orderStatusLabel: 'Approved',
    lines: [{itemCode: 'ITEM', acceptedQuantity: 10, rejectedQuantity: 0, movementId: 1}]})));
  const s = screen((path, options) => path.includes('report') ? Promise.resolve(json([reportRow]))
    : path.startsWith('/api/purchase-orders?') ? Promise.resolve(json({items: [{orderId: 4, orderNo: 'PO-4', supplierName: 'Supplier', statusLabel: 'Sent'}]}))
    : server(path, options));
  await signIn(s, 'ayse');
  fillHeader(s);
  s.node('notes').value = 'ayse notes';
  s.node('order').value = '4';
  await s.node('order').fire('change');
  await s.node('receipt-form').fire('submit');
  assert.equal(s.node('saved').hidden, false);
  assert.equal(s.node('report-rows').children.length, 1);

  await s.node('sign-out').fire('click');
  assert.equal(s.node('saved').hidden, true);
  assert.equal(s.node('saved').children.length, 0);
  assert.equal(s.node('lines').children.length, 0);
  assert.equal(s.node('order').children.length, 0);
  assert.equal(s.node('location').children.length, 0);
  for (const id of ['delivery-note', 'notes', 'received-on', 'report-receipt']) assert.equal(s.node(id).value, '', id);
  assert.equal(s.node('order-info').textContent, '');
  assert.equal(s.node('report-rows').children.length, 0);
  assert.equal(s.node('report-table').hidden, true);
  assert.equal(s.node('notice').textContent, '');
  assert.equal(s.run('user'), '');
  assert.equal(s.run('order'), null);
  assert.equal(s.run('posted'), '');
});

test('a save answered after its account signed out never reaches the next account, and stays scoped to its owner', async () => {
  const posts = [];
  let answerAyse;
  const storage = new Map();
  const s = screen(receiptsServer(posts, () => new Promise(resolve => { answerAyse = resolve; })), storage);
  await signIn(s, 'ayse');
  fillHeader(s);
  s.node('order').value = '4';
  await s.node('order').fire('change');
  const saving = s.node('receipt-form').fire('submit');
  await new Promise(r => setImmediate(r));
  assert.ok(storage.has('erp.purchasing.goods-receipt.pending:ayse'));

  await s.node('sign-out').fire('click');
  assert.equal(s.run('saving'), false);
  assert.equal(s.run('pending'), null);
  await signIn(s, 'mehmet');
  assert.equal(s.node('retry').hidden, true);
  assert.equal(s.node('delivery-note').disabled, false);

  answerAyse(failed(503, 'Service Unavailable')); // ayse's save answers now, in mehmet's session
  await saving;
  assert.equal(s.node('retry').hidden, true);
  assert.equal(s.node('delivery-note').disabled, false);
  assert.doesNotMatch(s.node('notice').textContent, /may or may not be posted|unconfirmed/);
  assert.equal(s.run('pending'), null);
  assert.equal(storage.has('erp.purchasing.goods-receipt.pending:mehmet'), false);
  assert.ok(storage.has('erp.purchasing.goods-receipt.pending:ayse')); // still ayse's to retry

  await s.node('retry').fire('click'); // mehmet cannot send it, even with the button forced
  assert.equal(posts.length, 1);

  s.run('signOut()');
  await signIn(s, 'ayse');
  assert.equal(s.node('retry').hidden, false);
  await s.node('retry').fire('click');
  assert.equal(posts.length, 2);
  assert.deepEqual([posts[1].key, posts[1].body, posts[1].auth], [posts[0].key, posts[0].body, 'Bearer token:ayse']);
  assert.equal(storage.has('erp.purchasing.goods-receipt.pending:ayse'), false);
});

test('a posted receipt answered after sign-out shows nothing to the next account', async () => {
  const posts = [];
  let answerAyse;
  const s = screen(receiptsServer(posts, () => new Promise(resolve => { answerAyse = resolve; })));
  await signIn(s, 'ayse');
  fillHeader(s);
  s.node('order').value = '4';
  await s.node('order').fire('change');
  const saving = s.node('receipt-form').fire('submit');
  await new Promise(r => setImmediate(r));
  await s.node('sign-out').fire('click');
  await signIn(s, 'mehmet');

  answerAyse(json({receiptId: 9, receiptNo: 'GR-9', orderNo: 'PO-4', orderStatusLabel: 'Approved', lines: []}));
  await saving;
  assert.equal(s.node('saved').hidden, true);
  assert.doesNotMatch(s.node('notice').textContent, /GR-9/);
  assert.equal(s.node('refresh').hidden, true);
  assert.equal(s.run('highlight'), null);
});

test('late order lines and a late 401 from the previous session neither fill nor sign out the next one', async () => {
  const late = {};
  let holdAyse = false;
  const s = screen((path, options) => {
    const who = whoHas(options.headers.get('Authorization'));
    if (path === '/api/auth/login') return Promise.resolve(json({accessToken: `token:${JSON.parse(options.body).userName}`}));
    if (path === '/api/auth/me') return Promise.resolve(json({userName: who}));
    if (holdAyse && who === 'ayse' && path === '/api/purchase-orders/4') return new Promise(resolve => { late.lines = resolve; });
    if (holdAyse && who === 'ayse' && path.includes('report')) return new Promise(resolve => { late.report = resolve; });
    return Promise.resolve(json(path.includes('report') ? [] : {items: []}));
  });
  await signIn(s, 'ayse');
  holdAyse = true;
  s.node('order').value = '4';
  const loading = s.node('order').fire('change');
  const reporting = s.node('run-report').fire('click');
  await s.node('sign-out').fire('click');
  await signIn(s, 'mehmet');

  late.lines(json(orderWith(4, 'AYSE-ITEM')));
  late.report(failed(401, 'Unauthorized'));
  await loading; await reporting;
  assert.equal(s.node('lines').children.length, 0);
  assert.equal(s.run('order'), null);
  assert.equal(s.node('entry').hidden, false); // mehmet is still signed in
  assert.equal(s.run('token'), 'token:mehmet');
  assert.doesNotMatch(s.node('report-notice').textContent, /Unauthorized/);
});

test('a report lookup that fails never leaves the earlier receipt on screen as its answer', async () => {
  let report = () => json([reportRow]);
  const s = screen(path => Promise.resolve(path.includes('report') ? report()
    : path.startsWith('/api/auth/login') ? json({accessToken: 'token-ayse'}) : path.startsWith('/api/auth/me') ? json({userName: 'ayse'}) : json({items: []})));
  await signIn(s, 'ayse');
  s.node('report-receipt').value = '9';
  await s.node('run-report').fire('click'); await new Promise(resolve => setImmediate(resolve));
  assert.equal(s.node('report-rows').children.length, 1);
  assert.equal(s.node('report-table').hidden, false);

  report = () => ({ok: false, status: 503, json: async () => ({title: 'Service unavailable'})});
  s.node('report-receipt').value = '10';
  await s.node('run-report').fire('click'); await new Promise(resolve => setImmediate(resolve));
  assert.equal(s.node('report-rows').children.length, 0);
  assert.equal(s.node('report-table').hidden, true);
  assert.equal(s.node('report-notice').dataset.error, 'true');
  assert.match(s.node('psql').textContent, /receipt_id=10 /);
});

test('the password is cleared once sign-in is sent, and again on sign-out', async () => {
  const s = screen((path, options) => Promise.resolve(path === '/api/auth/login'
    ? (JSON.parse(options.body).password === 'right' ? json({accessToken: 'token:ayse'}) : {ok: false, status: 401, json: async () => ({title: 'Wrong user name or password'})})
    : path === '/api/auth/me' ? json({userName: 'ayse'}) : json(path.includes('report') ? [] : {items: []})));
  s.node('username').value = 'ayse';
  s.node('password').value = 'wrong';
  await s.node('login').fire('submit');
  assert.equal(s.node('password').value, '', 'cleared after a refused sign-in');

  s.node('password').value = 'right';
  await s.node('login').fire('submit');
  assert.equal(s.node('password').value, '', 'cleared after a sign-in that worked');
  assert.equal(s.run('token'), 'token:ayse');

  s.node('password').value = 'typed while signed in';
  await s.node('sign-out').fire('click');
  assert.equal(s.node('password').value, '', 'the sign-in form comes back empty');
});

test('a refresh started by the earlier session stops and never changes what the next account sees', async () => {
  const posts = [], calls = [];
  let holdOrder = false, releaseOrder;
  const server = receiptsServer(posts, () => Promise.resolve(json({receiptId: 9, receiptNo: 'GR-9', orderNo: 'PO-4', orderStatusLabel: 'Approved',
    lines: [{itemCode: 'ITEM', acceptedQuantity: 10, rejectedQuantity: 0, movementId: 1}]})));
  const s = screen((path, options) => {
    calls.push({path, auth: options?.headers?.get('Authorization')});
    if (holdOrder && path === '/api/purchase-orders/4') { holdOrder = false; return new Promise(resolve => { releaseOrder = () => resolve(json(orderWith(4, 'ITEM'))); }); }
    if (path.startsWith('/api/purchase-orders?')) return Promise.resolve(json({items: [{orderId: 4, orderNo: 'PO-4', supplierName: 'Supplier', statusLabel: 'Sent'}]}));
    if (path.includes('report')) return Promise.resolve(json(options.headers.get('Authorization') === 'Bearer token:ayse' ? [reportRow] : []));
    return server(path, options);
  });
  await signIn(s, 'ayse');
  fillHeader(s);
  s.node('order').value = '4';
  await s.node('order').fire('change');

  // ayse posts; the refresh after it waits on the order's lines when ayse signs out and admin signs in.
  holdOrder = true;
  const saving = s.node('receipt-form').fire('submit');
  await new Promise(resolve => setImmediate(resolve));
  assert.ok(releaseOrder, 'the refresh is waiting on the order');
  await s.node('sign-out').fire('click');
  await signIn(s, 'admin');
  await new Promise(resolve => setImmediate(resolve));
  const before = calls.length;
  const adminScreen = () => ({notice: s.node('notice').textContent, report: s.node('report-notice').textContent, rows: s.node('report-rows').children.length,
    lines: s.node('lines').children.length, saved: s.node('saved').hidden, order: s.node('order').value, retry: s.node('retry').hidden});
  const seen = adminScreen();

  releaseOrder();
  await saving;
  await new Promise(resolve => setImmediate(resolve));

  assert.deepEqual(calls.slice(before), [], 'the old refresh sends nothing more, not even under the new account');
  assert.deepEqual(adminScreen(), seen);
  assert.equal(s.node('report-rows').children.length, 0);
  assert.equal(posts.length, 1, 'one receipt, never a second post');
});
