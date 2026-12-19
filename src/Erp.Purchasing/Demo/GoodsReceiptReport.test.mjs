// Tests for the goods receipt report screen. Run with: node --test src/Erp.Purchasing/Demo/GoodsReceiptReport.test.mjs
// The page's script runs in a small fake DOM, with fetch answered by each test.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { createContext, runInContext } from 'node:vm';

const html = readFileSync(new URL('./GoodsReceiptReport.html', import.meta.url), 'utf8');
const script = html.match(/<script>([\s\S]*?)<\/script>/)[1];

class Element {
  constructor(tag = 'div') {
    Object.assign(this, {tag, value: '', disabled: false, hidden: false, textContent: '', className: '', dataset: {}, children: [], listeners: {}});
  }
  addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
  async fire(type) { for (const fn of this.listeners[type] ?? []) await fn({preventDefault() {}}); }
  append(...children) { this.children.push(...children); }
  replaceChildren(...children) { this.children = children; }
  querySelector(tag) { return this.children.find(c => c.tag === tag) ?? null; }
}

function screen(fetch, {search = '', token = 'token-1'} = {}) {
  const nodes = new Map();
  const node = id => { if (!nodes.has(id)) nodes.set(id, new Element(id)); return nodes.get(id); };
  node('login-panel').append(new Element('p'));
  const storage = new Map(token ? [['erp.purchasing.token', token]] : []);
  const addresses = [];
  const ctx = createContext({
    fetch, Headers, URLSearchParams, Date, Number, JSON, Promise, AbortController, setTimeout, clearTimeout,
    sessionStorage: {getItem: k => storage.get(k) ?? null, setItem: (k, v) => storage.set(k, v), removeItem: k => storage.delete(k)},
    location: {pathname: '/purchasing/goods-receipts/report', search},
    history: {replaceState: (_s, _t, url) => addresses.push(url)},
    window: {print() { addresses.push('printed'); }},
    document: {getElementById: node, createElement: tag => new Element(tag)},
  });
  runInContext(script, ctx);
  return {node, storage, addresses, run: code => runInContext(code, ctx)};
}

const json = data => ({ok: true, status: 200, json: async () => data});
const row = (receiptId, lineNo = 1, extra = {}) => ({
  receiptId, receiptNo: `GR-2026-${String(receiptId).padStart(4, '0')}`, receivedOn: '2026-12-14', orderNo: 'PO-2026-0003',
  orderStatus: 'CLOSED', orderStatusLabel: 'Closed', supplierCode: 'SUP-1', supplierName: 'Anadolu Tekstil', locationCode: 'WH-MAIN',
  deliveryNoteNo: 'IRS-1', lineNo, itemCode: 'HM-0002', itemName: 'Cotton yarn', acceptedQuantity: 6, rejectedQuantity: 2,
  rejectionReason: 'Broken edge', movementId: 40 + lineNo, stockQuantityPosted: 6, billedQuantity: 0, returnedQuantity: 0,
  receivedBy: 'EMP-0007', inspectedBy: null, ...extra,
});
const settle = () => new Promise(resolve => setImmediate(resolve));
const text = tr => tr.children.map(td => td.textContent);

test('a receipt ID in the address runs the report for that receipt and shows its header once', async () => {
  const calls = [];
  const s = screen(async path => { calls.push(path); return json(path.startsWith('/api/auth/me') ? {userName: 'purchasing'} : [row(6, 1), row(6, 2)]); },
    {search: '?receiptId=6'});
  await settle(); await settle();

  assert.deepEqual(calls, ['/api/auth/me', '/api/goods-receipts/report?receiptId=6']);
  assert.equal(s.node('receipt-id').value, '6');
  assert.equal(s.node('receipt').hidden, false);
  assert.equal(s.node('receipt-title').textContent, 'Receipt ID 6 · GR-2026-0006');
  const facts = Object.fromEntries(s.node('receipt-facts').children.map(d => [d.children[0].textContent, d.children[1].textContent]));
  assert.equal(facts['Accepted / rejected'], '12 / 4');
  assert.equal(facts['Received by / inspected by'], 'EMP-0007 / -');
  const rows = s.node('rows').children;
  assert.equal(rows.length, 2);
  assert.ok(rows.every(tr => tr.className === 'highlight'));
  assert.equal(text(rows[0])[1], 'GR-2026-0006');
  assert.match(s.node('psql').textContent, /-v receipt_id=6 -f database\/reports\/p2p\/goods-receipts\.sql$/);
  assert.equal(s.node('notice').textContent, '2 receipt lines.');
  assert.deepEqual(s.addresses, ['/purchasing/goods-receipts/report?receiptId=6']);
});

test('an unknown receipt ID says so instead of showing an empty table', async () => {
  const s = screen(async path => json(path.startsWith('/api/auth/me') ? {} : []), {search: '?receiptId=999'});
  await settle(); await settle();
  assert.equal(s.node('results').hidden, true);
  assert.equal(s.node('receipt').hidden, true);
  assert.equal(s.node('notice').textContent, 'No goods receipt has receipt ID 999.');
  assert.equal(s.node('notice').dataset.error, 'true');
});

test('a bad receipt ID in the address is dropped, and bad filters never reach the API', async () => {
  const calls = [];
  const s = screen(async path => { calls.push(path); return json(path.startsWith('/api/auth/me') ? {} : []); }, {search: '?receiptId=6;drop'});
  await settle(); await settle();
  assert.equal(s.node('receipt-id').value, '');
  assert.deepEqual(calls, ['/api/auth/me', '/api/goods-receipts/report?']);

  s.node('receipt-id').value = '1.5';
  await s.node('filter-form').fire('submit');
  s.node('receipt-id').value = '';
  s.node('from').value = '2026-12-20'; s.node('to').value = '2026-12-01';
  await s.node('filter-form').fire('submit');
  assert.equal(calls.length, 2);
  assert.equal(s.node('notice').dataset.error, 'true');
});

test('a slow answer for an earlier filter never replaces a later one', async () => {
  const answers = [];
  const s = screen(path => path.startsWith('/api/auth/me') ? Promise.resolve(json({})) : new Promise(resolve => answers.push(resolve)), {search: '?receiptId=1'});
  await settle();
  s.node('receipt-id').value = '2';
  const second = s.node('filter-form').fire('submit');
  answers[1](json([row(2)]));
  await second;
  answers[0](json([row(1)])); // the first run answers last
  await settle();
  assert.equal(s.node('rows').children.length, 1);
  assert.equal(text(s.node('rows').children[0])[0], 2);
});

test('a failed or refused lookup never leaves the earlier receipt on the screen', async () => {
  let answer = path => json([row(6)]);
  const s = screen(async path => path.startsWith('/api/auth/me') ? json({}) : answer(path), {search: '?receiptId=6'});
  await settle(); await settle();
  assert.equal(s.node('receipt-title').textContent, 'Receipt ID 6 · GR-2026-0006');

  // The lookup for receipt 7 fails: receipt 6 must not stay on screen as if it were the answer.
  answer = () => ({ok: false, status: 503, json: async () => ({detail: 'Service unavailable'})});
  s.node('receipt-id').value = '7';
  await s.node('filter-form').fire('submit'); await settle();
  assert.equal(s.node('notice').dataset.error, 'true');
  assert.equal(s.node('rows').children.length, 0);
  assert.equal(s.node('results').hidden, true);
  assert.equal(s.node('receipt').hidden, true);
  assert.equal(s.node('receipt-title').textContent, '');
  assert.equal(s.node('receipt-facts').children.length, 0);

  // A refused filter clears it too.
  answer = () => json([row(6)]);
  s.node('receipt-id').value = '6';
  await s.node('filter-form').fire('submit'); await settle();
  assert.equal(s.node('rows').children.length, 1);
  s.node('receipt-id').value = 'abc';
  await s.node('filter-form').fire('submit'); await settle();
  assert.equal(s.node('rows').children.length, 0);
  assert.equal(s.node('receipt').hidden, true);
});

test('an expired session signs out and shows the sign-in', async () => {
  const s = screen(async () => ({ok: false, status: 401, json: async () => null}));
  await settle(); await settle();
  assert.equal(s.storage.has('erp.purchasing.token'), false);
  assert.equal(s.node('login-panel').hidden, false);
  assert.equal(s.node('filters').hidden, true);
  assert.equal(s.node('login-panel').children[0].textContent, 'Your session ended. Sign in again.');
});

test('without a token the screen asks to sign in, then runs the report', async () => {
  const calls = [];
  const s = screen(async (path, options) => {
    calls.push(path);
    if (path === '/api/auth/login') { assert.equal(JSON.parse(options.body).userName, 'purchasing'); return json({accessToken: 'new'}); }
    return json(path.startsWith('/api/auth/me') ? {} : [row(3)]);
  }, {token: null});
  assert.deepEqual(calls, []);
  s.node('username').value = 'purchasing'; s.node('password').value = 'x';
  await s.node('login').fire('submit');
  assert.deepEqual(calls, ['/api/auth/login', '/api/auth/me', '/api/goods-receipts/report?']);
  assert.equal(s.storage.get('erp.purchasing.token'), 'new');
  assert.equal(s.node('receipt').hidden, true); // no receipt ID: lines only
  assert.equal(s.node('rows').children.length, 1);
});

test('Print opens the browser print dialog, where Save as PDF is offered', async () => {
  const s = screen(async path => json(path.startsWith('/api/auth/me') ? {} : []));
  await settle(); await settle();
  await s.node('print').fire('click');
  assert.equal(s.addresses.at(-1), 'printed');
});

test('signing out clears the report, and an answer from before the sign-out never shows', async () => {
  let answer;
  const s = screen(path => path.startsWith('/api/auth/me') ? Promise.resolve(json({})) : new Promise(resolve => { answer = resolve; }),
    {search: '?receiptId=6'});
  await settle();
  await s.node('sign-out').fire('click');
  answer(json([row(6)])); // the earlier account's report answers after the sign-out
  await settle(); await settle();
  assert.equal(s.node('rows').children.length, 0);
  assert.equal(s.node('receipt-id').value, '');
  assert.equal(s.node('filters').hidden, true);
  assert.equal(s.node('results').hidden, true);
  assert.equal(s.node('login-panel').hidden, false);
});
