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

function screen(fetch) {
  const nodes = new Map();
  const node = id => { if (!nodes.has(id)) nodes.set(id, new Element(id)); return nodes.get(id); };
  node('login-panel').append(new Element('p'));
  const ctx = createContext({
    fetch, Headers, URLSearchParams, Date, Number, JSON, Promise,
    crypto: {randomUUID: (() => { let n = 0; return () => `key-${++n}`; })()},
    sessionStorage: {getItem: () => null, setItem() {}, removeItem() {}},
    Option: class extends Element { constructor(text, value) { super('option'); this.text = text; this.value = String(value); } },
    document: {getElementById: node, createElement: tag => new Element(tag)},
  });
  runInContext(script, ctx);
  return {node, run: code => runInContext(code, ctx)};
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

for (const status of [502, 503, 504]) {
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
