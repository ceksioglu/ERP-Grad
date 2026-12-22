import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { once } from 'node:events';
import { test } from 'node:test';
import { makeServer } from './server.mjs';
import { decodePage, displayDate, displayMoney, loginFailureMessage, pagePath, statusLabel } from './model.js';

async function listen(server) {
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  return server.address().port;
}
function json(res, status, value) {
  res.writeHead(status, { 'Content-Type': 'application/json', 'Set-Cookie': 'ignored=demo' });
  res.end(JSON.stringify(value));
}

test('one-based ERP pages report total rows and keep English formatting', () => {
  assert.equal(pagePath(8, 1), '/api/sales-orders?page=1&pageSize=8');
  assert.equal(pagePath(8, 43), '/api/sales-orders?page=43&pageSize=8');
  assert.deepEqual(decodePage({ items: [{ orderId: 43 }], page: 1, pageSize: 8, total: 9 }, 1, 8),
    { items: [{ orderId: 43 }], total: 9, nextPage: 2 });
  assert.deepEqual(decodePage({ items: [{ orderId: 9 }], page: 2, pageSize: 8, total: 9 }, 2, 8),
    { items: [{ orderId: 9 }], total: 9, nextPage: null });
  assert.throws(() => decodePage({ items: [{ orderId: -1 }], page: 1, pageSize: 8, total: 1 }, 1, 8), /invalid_page/);
  assert.throws(() => decodePage({ items: [{ orderId: 4 }], nextBeforeId: 3 }, 1, 8), /invalid_page/);
  assert.throws(() => decodePage({ items: [], page: 2, pageSize: 8, total: 0 }, 1, 8), /invalid_page/);
  assert.throws(() => pagePath(8, 0), /invalid_page_request/);
  assert.equal(statusLabel('CONFIRMED')[0], 'Confirmed');
  assert.equal(statusLabel('toString')[1], 'unknown');
  assert.match(displayDate('2026-12-08'), /Dec 8, 2026/);
  assert.match(displayMoney(9800, 'TRY'), /9,800\.00/);
  assert.match(displayMoney(12.34, 'JPY'), /12\.34/);
  assert.match(loginFailureMessage('account_locked', 'fallback'), /locked/);
  assert.match(loginFailureMessage('invalid_credentials', 'fallback'), /password/);
  assert.equal(loginFailureMessage('no_such_error', 'fallback'), 'fallback');
});

test('proxy forwards login and order reads without exposing upstream cookies', async t => {
  const seen = [];
  const source = createServer(async (req, res) => {
    let data = '';
    for await (const chunk of req) data += chunk;
    seen.push([req.method, req.url, req.headers.authorization, req.headers['accept-language']]);
    if (req.url === '/api/auth/login') {
      assert.deepEqual(JSON.parse(data), { userName: 'unit-user', password: 'synthetic-unit-input' });
      return json(res, 200, { accessToken: 'synthetic-unit-token' });
    }
    if (!req.headers.authorization) return json(res, 401, { code: 'unauthorized' });
    if (req.url === '/api/sales-orders/4') return json(res, 200, { orderId: 4, lines: [{ itemId: 8 }] });
    return json(res, 200, { items: [{ orderId: 4 }], page: 8, pageSize: 8, total: 60 });
  });
  const apiPort = await listen(source);
  t.after(() => source.close());
  const frontend = makeServer({ apiPort });
  const uiPort = await listen(frontend);
  t.after(() => frontend.close());
  const base = `http://127.0.0.1:${uiPort}`;
  const home = await fetch(base);
  assert.equal(home.status, 200);
  assert.match(home.headers.get('content-security-policy'), /frame-ancestors 'none'/);
  assert.match(await home.text(), /Sales orders/);
  assert.equal((await fetch(base + '/README.md')).status, 404);
  const options = { method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ userName: 'unit-user', password: 'synthetic-unit-input' }) };
  const auth = await fetch(base + '/api/auth/login', options);
  assert.equal(auth.status, 200);
  assert.equal(auth.headers.get('set-cookie'), null);
  assert.equal(auth.headers.get('cache-control'), 'no-store');
  assert.deepEqual(await auth.json(), { accessToken: 'synthetic-unit-token' });
  const unauth = await fetch(base + '/api/sales-orders');
  assert.equal(unauth.status, 401);
  const headers = { Authorization: 'Bearer synthetic-unit-token' };
  const list = await fetch(base + pagePath(8, 8), { headers });
  assert.equal(list.status, 200);
  assert.equal((await list.json()).items[0].orderId, 4);
  const detail = await fetch(base + '/api/sales-orders/4', { headers });
  assert.equal((await detail.json()).lines[0].itemId, 8);
  assert.equal((await fetch(base + '/api/sales-orders', { ...options, headers })).status, 400);
  assert.equal((await fetch(base + '/api/sales-orders/4/cancellation', options)).status, 404);
  for (const query of ['unrelated=1','page=0','page=100001','pageSize=201','page=1&page=2','beforeId=8'])
    assert.equal((await fetch(base + '/api/sales-orders?' + query, { headers })).status, 400);
  assert.equal((await fetch(base + '/api/auth/login', {
    ...options, headers: { ...options.headers, Origin: 'https://foreign.test' },
  })).status, 403);
  assert.deepEqual(seen, [
    ['POST', '/api/auth/login', undefined, 'en-US'],
    ['GET', '/api/sales-orders', undefined, 'en-US'],
    ['GET', '/api/sales-orders?page=8&pageSize=8', 'Bearer synthetic-unit-token', 'en-US'],
    ['GET', '/api/sales-orders/4', 'Bearer synthetic-unit-token', 'en-US'],
  ]);
});

test('proxy reports a clear unavailable error instead of trusting a redirect', async t => {
  const source = createServer((_req, res) => {
    res.writeHead(302, { Location: 'https://unallowed.test/' });
    res.end();
  });
  const apiPort = await listen(source);
  t.after(() => source.close());
  const frontend = makeServer({ apiPort });
  const uiPort = await listen(frontend);
  t.after(() => frontend.close());
  const result = await fetch(`http://127.0.0.1:${uiPort}/api/sales-orders`);
  assert.equal(result.status, 502);
  assert.equal((await result.json()).code, 'api_unavailable');
});
