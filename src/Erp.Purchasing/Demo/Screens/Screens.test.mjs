// Tests for the Purchasing screens. Run with: node --test src/Erp.Purchasing/Demo/Screens/
// The pages' scripts run in a small fake DOM (fake-dom.mjs), with fetch answered by each test.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { load, json } from './fake-dom.mjs';

const page = items => json({items, page: 1, pageSize: 200, total: items.length});
const requisition = (id, status = 'DRAFT', lines = []) => ({
  requisitionId: id, requisitionNo: `PR-${id}`, departmentId: 3, requestedOn: '2026-12-13', requiredBy: '2026-12-20', priority: 'MEDIUM',
  priorityLabel: 'Medium', status, statusLabel: status, notes: null, lines,
});
const lookups = path => {
  if (path.startsWith('/api/departments')) return page([{departmentId: 3, departmentCode: 'STN', departmentName: 'Purchasing', isActive: true}]);
  if (path.startsWith('/api/items')) return page([{itemId: 2, itemCode: 'HM-0002', itemName: 'Board', unitLabel: 'Piece', isPurchasable: true, isActive: true}]);
  if (path.startsWith('/api/suppliers')) return page([{supplierId: 2, supplierCode: 'T-0002', supplierName: 'Supplier', isActive: true}]);
  if (path.startsWith('/api/stock-locations')) return page([{locationId: 1, locationCode: 'DEPO', locationName: 'Main'}]);
  return null;
};

async function fillDraft(s) {
  s.node('department').value = '3';
  s.node('required-by').value = '2026-12-20';
  await s.node('department').fire('change');
}

test('after an unclear 503 the form stays locked and Retry sends the same values with the same key, once', async () => {
  const posts = [];
  const s = load('Requisitions.html', (path, options) => {
    if (options?.method === 'POST' && path === '/api/purchase-requisitions') {
      posts.push({key: options.headers.get('Idempotency-Key'), body: options.body});
      return Promise.resolve(posts.length === 1 ? json({title: 'Service unavailable'}, 503) : json(requisition(7)));
    }
    if (path.startsWith('/api/purchase-requisitions')) return Promise.resolve(path.includes('/7') ? json(requisition(7)) : page([]));
    return Promise.resolve(lookups(path));
  });
  await s.started;
  await fillDraft(s);
  assert.equal(s.node('create').disabled, false);

  await s.node('create-form').fire('submit');
  assert.equal(s.node('retry').hidden, false);
  assert.match(s.node('notice').textContent, /HTTP 503/);
  assert.equal(s.node('department').disabled, true); // the values sent stay as they were
  assert.equal(s.node('create').disabled, true);      // no second, new request
  s.node('department').value = '9';                   // even if something changes, Retry sends what was sent

  await s.node('retry').fire('click');
  assert.equal(posts.length, 2);
  assert.deepEqual(posts[1], posts[0]);
  assert.equal(JSON.parse(posts[0].body).departmentId, 3);
  assert.equal(s.node('retry').hidden, true);
  assert.match(s.node('saved').textContent, /Requisition ID 7/);
});

test('a refused request (4xx) is final: no Retry, and the form unlocks', async () => {
  const s = load('Requisitions.html', (path, options) => {
    if (options?.method === 'POST') return Promise.resolve(json({title: 'The department is inactive.', code: 'purchasing_department_inactive'}, 409));
    return Promise.resolve(lookups(path) ?? page([]));
  });
  await s.started;
  await fillDraft(s);
  await s.node('create-form').fire('submit');
  assert.equal(s.node('retry').hidden, true);
  assert.equal(s.node('notice').textContent, 'The department is inactive.');
  assert.equal(s.node('notice').dataset.error, 'true');
  assert.equal(s.node('create').disabled, false);
});

test('when the save works but the refresh fails, the confirmation stays and Refresh only reads', async () => {
  let posts = 0, listFails = false;
  const s = load('Requisitions.html', (path, options) => {
    if (options?.method === 'POST') { posts++; return Promise.resolve(json(requisition(8))); }
    if (path.startsWith('/api/purchase-requisitions?')) return Promise.resolve(listFails ? json({title: 'Gateway timeout'}, 504) : page([requisition(8)]));
    if (path === '/api/purchase-requisitions/8') return Promise.resolve(json(requisition(8)));
    return Promise.resolve(lookups(path));
  });
  await s.started;
  await fillDraft(s);
  listFails = true;
  await s.node('create-form').fire('submit');
  assert.equal(posts, 1);
  assert.match(s.node('saved').textContent, /Requisition ID 8 · PR-8/);
  assert.equal(s.node('saved').hidden, false);
  assert.match(s.node('refresh-notice').textContent, /didn't refresh.*Gateway timeout/);
  assert.equal(s.node('retry').hidden, true); // it was saved: nothing to retry

  listFails = false;
  await s.node('refresh').fire('click');
  assert.equal(posts, 1); // Refresh never saves again
  assert.equal(s.node('refresh-notice').textContent, '');
  assert.match(s.node('saved').textContent, /Requisition ID 8/);
});

test('a late answer or a late error for an earlier choice is ignored', async () => {
  const answers = {};
  const order = id => ({orderId: id, orderNo: `PO-${id}`, supplierId: 2, supplierName: 'Supplier', orderedOn: '2026-12-01', expectedOn: '2026-12-20',
    paymentTermsDays: 30, currencyCode: 'TRY', status: 'DRAFT', statusLabel: 'Draft', netAmount: 0, lines: []});
  const s = load('Orders.html', path => {
    const m = path.match(/^\/api\/purchase-orders\/(\d+)$/);
    if (m) return new Promise((resolve, reject) => { answers[m[1]] = {resolve, reject}; });
    return Promise.resolve(lookups(path) ?? page([]));
  });
  await s.started;
  const first = s.run('pick(1)');
  const second = s.run('pick(2)');
  answers['2'].resolve(json(order(2)));
  await second;
  answers['1'].reject(new TypeError('network down')); // the earlier choice fails last
  await first;
  assert.equal(s.run('current.orderId'), 2);
  assert.equal(s.node('detail-title').textContent, 'PO-2 · Draft');
  assert.equal(s.node('notice').textContent, ''); // its error isn't shown under the later choice
});

test('an invoice with no lines is not matched, cannot be approved, and leaves the order billing incomplete', async () => {
  const invoice = (id, status) => ({invoiceId: id, invoiceNo: `INV-${id}`, orderId: 5, orderNo: 'PO-5', supplierId: 2, currencyCode: 'TRY', issuedOn: '2026-12-13',
    dueOn: '2027-01-12', subtotalAmount: 0, taxAmount: 0, totalAmount: id === 1 ? 120 : 0, paidAmount: 0, creditedAmount: 0, refundedAmount: 0,
    balanceDue: 0, status, statusLabel: status, recordedBy: 4, approvedBy: null, lines: []});
  const matchLine = {invoiceLineId: 1, lineNo: 1, receiptLineId: 1, itemCode: 'HM-0002', orderedQuantity: 1, orderPrice: 100, acceptedQuantity: 1, returnedQuantity: 0,
    billedQuantity: 1, invoiceQuantity: 1, invoicePrice: 100, quantityVariance: 0, priceVariance: 0, amountVariance: 0, orderLineBilledQuantity: 1, orderLineKeptQuantity: 1, matched: true};
  const s = load('Invoices.html', path => {
    if (path === '/api/supplier-invoices/2') return Promise.resolve(json(invoice(2, 'RECEIVED')));
    if (path === '/api/supplier-invoices/1/three-way-match') return Promise.resolve(json({invoiceId: 1, matched: true, lines: [matchLine]}));
    // The API says an invoice with no lines is not matched.
    if (path === '/api/supplier-invoices/2/three-way-match') return Promise.resolve(json({invoiceId: 2, matched: false, lines: []}));
    if (path === '/api/supplier-invoices/2/credit-notes') return Promise.resolve(json([]));
    if (path.startsWith('/api/supplier-invoices?orderId=5')) return Promise.resolve(page([invoice(1, 'APPROVED'), invoice(2, 'RECEIVED')]));
    if (path === '/api/purchase-orders/5') return Promise.resolve(json({orderId: 5, orderNo: 'PO-5', lines: []}));
    return Promise.resolve(lookups(path) ?? page([]));
  });
  await s.started;
  await s.run('pick(2)');
  assert.equal(s.node('match-badge').textContent, 'Not matched');
  assert.match(s.node('match-note').textContent, /no lines/);
  assert.equal(s.node('approve').disabled, true);
  assert.match(s.node('order-billing').textContent, /Order billing incomplete.*1 of 2 invoices on PO-5 not matched/);
});

test('payment amounts add up in cents, and an amount above the balance blocks the payment', async () => {
  const s = load('Payments.html', path => {
    if (path.startsWith('/api/supplier-invoices?supplierId=2')) return Promise.resolve(page([
      {invoiceId: 1, invoiceNo: 'INV-1', supplierId: 2, currencyCode: 'TRY', issuedOn: '2026-12-01', dueOn: '2026-12-31', totalAmount: 10, balanceDue: 0.3, status: 'APPROVED', statusLabel: 'Approved'},
      {invoiceId: 2, invoiceNo: 'INV-2', supplierId: 2, currencyCode: 'TRY', issuedOn: '2026-12-01', dueOn: '2026-12-31', totalAmount: 10, balanceDue: 5, status: 'DISPUTED', statusLabel: 'Disputed'},
    ]));
    return Promise.resolve(lookups(path) ?? page([]));
  }, '?supplierId=2');
  await s.started;
  const rows = s.node('open').children;
  assert.equal(rows.length, 1); // a disputed invoice can't be paid (PUR-13)
  const amount = rows[0].querySelector('.amount');
  amount.value = '0.1';
  s.run('page.update()');
  assert.equal(s.run('totalCents()'), 10);
  assert.equal(s.node('pay').disabled, false);
  amount.value = '0.31';
  s.run('page.update()');
  assert.equal(s.node('pay').disabled, true);
  assert.match(s.node('total').textContent, /more than the invoice allows/);
});

test('a late list answer for an earlier status filter never replaces the list of the chosen filter', async () => {
  const answers = {};
  const s = load('Requisitions.html', path => {
    if (path.startsWith('/api/purchase-requisitions?')) {
      const status = new URLSearchParams(path.split('?')[1]).get('status') ?? 'ALL';
      if (status === 'ALL') return Promise.resolve(page([]));
      return new Promise(resolve => { answers[status] = resolve; });
    }
    return Promise.resolve(lookups(path));
  });
  await s.started;
  s.node('status-filter').value = 'DRAFT';
  const first = s.node('status-filter').fire('change');
  s.node('status-filter').value = 'APPROVED';
  const second = s.node('status-filter').fire('change');
  answers.APPROVED(page([requisition(2, 'APPROVED')]));
  await second;
  answers.DRAFT(page([requisition(1, 'DRAFT'), requisition(3, 'DRAFT')])); // the earlier filter answers last
  await first;
  const rows = s.node('list').children;
  assert.equal(rows.length, 1);
  assert.equal(rows[0].dataset.id, 2);
  assert.equal(s.node('list-note').textContent, '1 requisition.');
});

test('a save that never answers times out: Retry and Refresh come back, and Retry sends the same key', async () => {
  const posts = [];
  const s = load('Requisitions.html', (path, options) => {
    if (options?.method === 'POST') {
      posts.push({key: options.headers.get('Idempotency-Key'), body: options.body});
      if (posts.length === 1) return new Promise((_, reject) => options.signal.addEventListener('abort', () => reject(new DOMException('aborted', 'AbortError'))));
      return Promise.resolve(json(requisition(9)));
    }
    if (path === '/api/purchase-requisitions/9') return Promise.resolve(json(requisition(9)));
    return Promise.resolve(lookups(path) ?? page([]));
  });
  await s.started;
  s.run('requestTimeoutMs = 20');
  await fillDraft(s);
  await s.node('create-form').fire('submit');
  assert.match(s.node('notice').textContent, /No complete answer within 0.02 seconds/);
  assert.equal(s.node('retry').hidden, false);
  assert.equal(s.node('refresh').disabled, false); // the user can check before retrying
  assert.equal(s.node('create').disabled, true);
  await s.node('refresh').fire('click');
  assert.equal(posts.length, 1); // Refresh only reads
  await s.node('retry').fire('click');
  assert.equal(posts.length, 2);
  assert.deepEqual(posts[1], posts[0]);
  assert.match(s.node('saved').textContent, /Requisition ID 9/);
});

test('when the session ends during an unconfirmed save, signing in again keeps Retry with the original key', async () => {
  const posts = [];
  const s = load('Requisitions.html', (path, options) => {
    if (path === '/api/auth/login') return Promise.resolve(json({accessToken: 'new-token'}));
    if (options?.method === 'POST') {
      posts.push({key: options.headers.get('Idempotency-Key'), body: options.body, auth: options.headers.get('Authorization')});
      if (posts.length === 1) return Promise.resolve(json({title: 'Service unavailable'}, 503));
      if (posts.length === 2) return Promise.resolve(json({title: 'Unauthorized'}, 401)); // the session expired meanwhile
      return Promise.resolve(json(requisition(10)));
    }
    if (path === '/api/purchase-requisitions/10') return Promise.resolve(json(requisition(10)));
    return Promise.resolve(lookups(path) ?? page([]));
  });
  await s.started;
  await fillDraft(s);
  await s.node('create-form').fire('submit');
  await s.node('retry').fire('click');
  assert.equal(s.node('app').hidden, true); // signed out
  assert.match(s.node('login-note').textContent, /before the save was confirmed/);

  s.node('password').value = 'pw';
  await s.node('login').fire('submit');
  assert.equal(s.node('app').hidden, false);
  assert.equal(s.node('retry').hidden, false);
  assert.match(s.node('notice').textContent, /still unconfirmed/);
  assert.equal(s.node('create').disabled, true);
  await s.node('retry').fire('click');
  assert.equal(posts.length, 3);
  assert.equal(posts[2].key, posts[0].key);
  assert.equal(posts[2].body, posts[0].body);
  assert.equal(posts[2].auth, 'Bearer new-token');
  assert.match(s.node('saved').textContent, /Requisition ID 10/);
});

test('a reload keeps the unconfirmed save, so Retry sends the same request and key', async () => {
  const storage = new Map([['erp.purchasing.token', 'token']]);
  const posts = [];
  const fetch = (path, options) => {
    if (options?.method === 'POST') {
      posts.push({key: options.headers.get('Idempotency-Key'), body: options.body, path});
      return Promise.resolve(posts.length === 1 ? json({title: 'Bad gateway'}, 502) : json(requisition(11)));
    }
    return Promise.resolve(lookups(path) ?? page([]));
  };
  const before = load('Requisitions.html', fetch, '', storage);
  await before.started;
  await fillDraft(before);
  await before.node('create-form').fire('submit');
  assert.equal(before.node('retry').hidden, false);

  const after = load('Requisitions.html', fetch, '', storage); // the page reloads
  await after.started;
  assert.equal(after.node('retry').hidden, false);
  assert.equal(after.node('create').disabled, true);
  await after.node('retry').fire('click');
  assert.equal(posts.length, 2);
  assert.deepEqual(posts[1], posts[0]);
  assert.match(after.node('saved').textContent, /saved/);
  assert.equal(storage.has('erp.purchasing.pending:/purchasing/Requisitions.html:purchasing'), false);
});

test('an answer whose body stalls halfway is given up on, and Retry sends the same key', async () => {
  const posts = [];
  const s = load('Requisitions.html', (path, options) => {
    if (options?.method === 'POST') {
      posts.push({key: options.headers.get('Idempotency-Key'), body: options.body});
      // The first answer's status and headers arrive (201), then its body never finishes.
      if (posts.length === 1) return Promise.resolve({ok: true, status: 201, json: () => new Promise(() => {})});
      return Promise.resolve(json(requisition(12)));
    }
    if (path === '/api/purchase-requisitions/12') return Promise.resolve(json(requisition(12)));
    return Promise.resolve(lookups(path) ?? page([]));
  });
  await s.started;
  s.run('requestTimeoutMs = 20');
  await fillDraft(s);
  await s.node('create-form').fire('submit');
  assert.match(s.node('notice').textContent, /No complete answer within 0.02 seconds/);
  assert.equal(s.node('retry').hidden, false);
  assert.equal(s.node('saved').textContent, ''); // nothing is shown as saved from a half answer
  await s.node('retry').fire('click');
  assert.equal(posts.length, 2);
  assert.deepEqual(posts[1], posts[0]);
  assert.match(s.node('saved').textContent, /Requisition ID 12/);
});

test('a success whose body is not readable counts as unclear, and keeps the request and key', async () => {
  const posts = [];
  const s = load('Requisitions.html', (path, options) => {
    if (options?.method === 'POST') {
      posts.push(options.headers.get('Idempotency-Key'));
      if (posts.length === 1) return Promise.resolve({ok: true, status: 201, json: () => Promise.reject(new SyntaxError('Unexpected token <'))});
      return Promise.resolve(json(requisition(13)));
    }
    return Promise.resolve(lookups(path) ?? page([]));
  });
  await s.started;
  await fillDraft(s);
  await s.node('create-form').fire('submit');
  assert.match(s.node('notice').textContent, /answered 201 but its answer couldn't be read/);
  assert.equal(s.node('retry').hidden, false);
  await s.node('retry').fire('click');
  assert.equal(posts[1], posts[0]);
});

test('a reload while the save is still running keeps it: it was stored before it was sent', async () => {
  const storage = new Map([['erp.purchasing.token', 'token']]);
  const posts = [];
  const fetch = (path, options) => {
    if (options?.method === 'POST') {
      posts.push({key: options.headers.get('Idempotency-Key'), body: options.body});
      return posts.length === 1 ? new Promise(() => {}) : Promise.resolve(json(requisition(14))); // the first never answers: the page reloads
    }
    return Promise.resolve(lookups(path) ?? page([]));
  };
  const before = load('Requisitions.html', fetch, '', storage);
  await before.started;
  await fillDraft(before);
  before.node('create-form').fire('submit'); // still running
  assert.equal(posts.length, 1);
  assert.ok(storage.has('erp.purchasing.pending:/purchasing/Requisitions.html:purchasing'));

  const after = load('Requisitions.html', fetch, '', storage);
  await after.started;
  assert.equal(after.node('retry').hidden, false);
  assert.match(after.node('notice').textContent, /still unconfirmed/);
  await after.node('retry').fire('click');
  assert.equal(posts.length, 2);
  assert.deepEqual(posts[1], posts[0]);
  assert.equal(storage.has('erp.purchasing.pending:/purchasing/Requisitions.html:purchasing'), false);
});

test('another account never gets the unconfirmed save; the account that started it does', async () => {
  const storage = new Map([['erp.purchasing.token', 'token']]);
  const posts = [];
  const user = {name: 'purchasing'};
  const fetch = (path, options) => {
    if (path === '/api/auth/login') return Promise.resolve(json({accessToken: 'token-' + user.name}));
    if (options?.method === 'POST') {
      posts.push({key: options.headers.get('Idempotency-Key'), body: options.body});
      return Promise.resolve(posts.length === 1 ? json({title: 'Service unavailable'}, 503) : json(requisition(15)));
    }
    return Promise.resolve(lookups(path) ?? page([]));
  };
  const s = load('Requisitions.html', fetch, '', storage, user);
  await s.started;
  await fillDraft(s);
  await s.node('create-form').fire('submit');
  assert.equal(s.node('retry').hidden, false);

  // Sign out, and sign in on the same tab as another account.
  await s.node('sign-out').fire('click');
  user.name = 'admin';
  await s.node('login').fire('submit');
  assert.equal(s.node('retry').hidden, true);
  assert.equal(s.node('notice').textContent, '');
  assert.equal(s.node('department').value, ''); // admin starts with an empty form, not purchasing's values
  await fillDraft(s);
  assert.equal(s.node('create').disabled, false); // admin works as normal
  assert.ok(storage.has('erp.purchasing.pending:/purchasing/Requisitions.html:purchasing')); // still kept for its owner

  // A reload as admin doesn't bring it back either.
  const asAdmin = load('Requisitions.html', fetch, '', storage, user);
  await asAdmin.started;
  assert.equal(asAdmin.node('retry').hidden, true);

  // Back as the account that started it: Retry sends the same request and key.
  await asAdmin.node('sign-out').fire('click');
  user.name = 'purchasing';
  await asAdmin.node('login').fire('submit');
  assert.equal(asAdmin.node('retry').hidden, false);
  await asAdmin.node('retry').fire('click');
  assert.equal(posts.length, 2);
  assert.deepEqual(posts[1], posts[0]);
});

test('a list that fails while a screen opens keeps the user signed in, says why, and Refresh starts it again', async () => {
  let suppliersFail = true;
  const s = load('Requisitions.html', path => {
    if (path.startsWith('/api/suppliers') && suppliersFail) return Promise.resolve(json({title: 'Service unavailable'}, 503));
    return Promise.resolve(lookups(path) ?? page([]));
  });
  await s.started;
  assert.equal(s.node('app').hidden, false); // still signed in
  assert.equal(s.node('login-panel').hidden, true);
  assert.match(s.node('refresh-notice').textContent, /couldn't load: Service unavailable.*Refresh/);
  suppliersFail = false;
  await s.node('refresh').fire('click');
  assert.equal(s.node('refresh-notice').textContent, '');
  assert.ok(s.node('order-supplier').children.length > 1); // the supplier list is loaded now
});

test("the invoice screen opened for an order lists that order's invoices and opens its newest live one", async () => {
  const listed = [];
  const invoice = (id, status) => ({invoiceId: id, invoiceNo: `INV-${id}`, orderId: 5, orderNo: 'PO-5', supplierId: 2, currencyCode: 'TRY', issuedOn: '2026-12-13',
    dueOn: '2027-01-12', subtotalAmount: 0, taxAmount: 0, totalAmount: 0, paidAmount: 0, creditedAmount: 0, refundedAmount: 0, balanceDue: 0,
    status, statusLabel: status, recordedBy: 4, approvedBy: null, lines: []});
  const s = load('Invoices.html', path => {
    if (path.startsWith('/api/supplier-invoices?')) {
      listed.push(path);
      return Promise.resolve(page(path.includes('orderId=5') ? [invoice(4, 'CANCELLED'), invoice(3, 'APPROVED')] : [invoice(9, 'RECEIVED')]));
    }
    const m = path.match(/^\/api\/supplier-invoices\/(\d+)(\/three-way-match|\/credit-notes)?$/);
    if (m && !m[2]) return Promise.resolve(json(invoice(Number(m[1]), Number(m[1]) === 4 ? 'CANCELLED' : 'APPROVED')));
    if (m && m[2] === '/credit-notes') return Promise.resolve(json([]));
    if (m) return Promise.resolve(json({invoiceId: Number(m[1]), matched: true, lines: []}));
    if (path === '/api/purchase-orders/5') return Promise.resolve(json({orderId: 5, orderNo: 'PO-5', supplierName: 'Supplier', currencyCode: 'TRY', orderedOn: '2026-12-01', lines: []}));
    return Promise.resolve(lookups(path) ?? page([]));
  }, '?orderId=5');
  await s.started;
  assert.ok(listed.some(p => p.includes('orderId=5') && !p.includes('pageSize=200&page=1&orderId')));
  assert.equal(s.node('order-filter').value, '5');
  assert.equal([...s.node('list').children].length, 2);
  assert.equal(s.run('current.invoice.invoiceId'), 3); // the live invoice, not the cancelled one
});

// Session boundaries, shared by every Purchasing screen: nothing of one account stays on the screen, in memory or in
// a late answer for the next account.

const tick = () => new Promise(r => setTimeout(r, 5));
const draftOrder = id => ({orderId: id, orderNo: `PO-${id}`, supplierId: 2, supplierName: 'Supplier', orderedOn: '2026-12-01', expectedOn: '2026-12-20',
  paymentTermsDays: 30, currencyCode: 'TRY', status: 'DRAFT', statusLabel: 'Draft', netAmount: 0,
  lines: [{orderLineId: 1, lineNo: 1, itemCode: 'HM-0002', itemName: 'Board', quantity: 5, unitPrice: 10, receivedQuantity: 0, openQuantity: 5, netAmount: 50}]});

async function signInAs(s, user, name) {
  await s.node('sign-out').fire('click');
  user.name = name;
  s.node('username').value = name;
  await s.node('login').fire('submit');
}

test('signing out clears the lists, the open document, the choices and the confirmation of the account that leaves', async () => {
  const user = {name: 'purchasing'};
  const s = load('Orders.html', (path, options) => {
    if (path === '/api/auth/login') return Promise.resolve(json({accessToken: 'token-' + user.name}));
    if (path === '/api/purchase-orders/5') return Promise.resolve(json(draftOrder(5)));
    if (options?.method === 'POST') return Promise.resolve(json({...draftOrder(5), status: 'APPROVED', statusLabel: 'Approved'}));
    if (path.startsWith('/api/purchase-orders')) return Promise.resolve(page([draftOrder(5)]));
    return Promise.resolve(lookups(path) ?? page([]));
  }, '', undefined, user);
  await s.started;
  await s.run('pick(5)');
  s.node('supplier').value = '2';
  s.node('notes').value = 'purchasing notes';
  await s.run('change("approve")');
  assert.equal(s.node('saved').hidden, false);
  assert.ok(s.node('list').children.length > 0);
  assert.ok(s.node('lines').children.length > 0);

  await s.node('sign-out').fire('click');
  assert.equal(s.node('app').hidden, true);
  assert.equal(s.node('saved').hidden, true);
  assert.equal(s.node('saved').children.length, 0);
  for (const id of ['list', 'facts', 'lines', 'receipts', 'invoices', 'next', 'supplier', 'line-item']) assert.equal(s.node(id).children.length, 0, id);
  assert.equal(s.node('supplier').value, '');
  assert.equal(s.node('detail-body').hidden, true);
  assert.equal(s.node('detail-empty').hidden, false);
  for (const id of ['who', 'notice', 'detail-title', 'list-note']) assert.equal(s.node(id).textContent, '', id);
  assert.equal(s.run('current'), null);
  assert.equal(s.run('me'), null);
  assert.equal(s.run('Object.keys(cache).length'), 0); // master data is read again by the next account
});

test('an answer for the account that signed out never reaches the next account, and a late 401 never signs it out', async () => {
  const user = {name: 'purchasing'};
  const held = {};
  const s = load('Orders.html', (path, options) => {
    const auth = options?.headers?.get('Authorization');
    if (path === '/api/auth/login') return Promise.resolve(json({accessToken: 'token-' + user.name}));
    if (auth === 'Bearer token' && path === '/api/purchase-orders/5') return new Promise(resolve => { held.order = resolve; });
    if (auth === 'Bearer token' && path.startsWith('/api/purchase-orders?')) return new Promise(resolve => { held.list = resolve; });
    return Promise.resolve(lookups(path) ?? page([]));
  }, '', undefined, user);
  const starting = s.started; // purchasing's list is still loading
  s.run('pick(5)');
  await tick();
  await signInAs(s, user, 'admin');
  assert.equal(s.node('app').hidden, false);

  held.order(json(draftOrder(5)));
  held.list(json({title: 'Unauthorized'}, 401)); // purchasing's old token expired: not admin's business
  await tick();
  assert.equal(s.run('current'), null);
  assert.equal(s.node('detail-body').hidden, true);
  assert.equal(s.node('lines').children.length, 0);
  assert.equal(s.node('app').hidden, false); // admin is still signed in
  assert.equal(s.run('token'), 'token-admin');
  assert.equal(s.node('login-note').textContent, '');
  void starting;
});

test('a write answered after its account signed out stays with that account: never shown to, or sent by, the next one', async () => {
  const user = {name: 'purchasing'};
  const storage = new Map([['erp.purchasing.token', 'token']]);
  const posts = [];
  let answerFirst;
  const s = load('Requisitions.html', (path, options) => {
    if (path === '/api/auth/login') return Promise.resolve(json({accessToken: 'token-' + user.name}));
    if (options?.method === 'POST') {
      posts.push({key: options.headers.get('Idempotency-Key'), body: options.body, auth: options.headers.get('Authorization')});
      return posts.length === 1 ? new Promise(resolve => { answerFirst = resolve; }) : Promise.resolve(json(requisition(16)));
    }
    if (path === '/api/purchase-requisitions/16') return Promise.resolve(json(requisition(16)));
    return Promise.resolve(lookups(path) ?? page([]));
  }, '', storage, user);
  await s.started;
  await fillDraft(s);
  s.node('create-form').fire('submit');
  await tick();
  const ownKey = 'erp.purchasing.pending:/purchasing/Requisitions.html:purchasing';
  assert.ok(storage.has(ownKey));

  await signInAs(s, user, 'admin');
  answerFirst(json({title: 'Service unavailable'}, 503)); // purchasing's save answers now, in admin's session
  await tick();
  assert.equal(s.node('retry').hidden, true);
  assert.doesNotMatch(s.node('notice').textContent, /503|unconfirmed/);
  assert.equal(s.node('department').disabled, false); // admin's form isn't locked by someone else's save
  assert.equal(s.run('posting.pending'), null);
  assert.ok(storage.has(ownKey)); // still kept for its owner
  assert.equal(storage.has('erp.purchasing.pending:/purchasing/Requisitions.html:admin'), false);

  s.node('retry').hidden = false; // even a forced Retry sends nothing for admin
  await s.node('retry').fire('click');
  assert.equal(posts.length, 1);

  await signInAs(s, user, 'purchasing');
  assert.equal(s.node('retry').hidden, false);
  await s.node('retry').fire('click');
  assert.equal(posts.length, 2);
  assert.deepEqual([posts[1].key, posts[1].body], [posts[0].key, posts[0].body]);
  assert.equal(posts[1].auth, 'Bearer token-purchasing');
  assert.equal(storage.has(ownKey), false);
});

test('the password is cleared once sign-in is sent, and again on sign-out', async () => {
  const user = {name: 'purchasing'};
  const s = load('Orders.html', (path, options) => {
    if (path === '/api/auth/login') {
      return Promise.resolve(JSON.parse(options.body).password === 'right' ? json({accessToken: 'token-' + user.name}) : json({title: 'Wrong user name or password'}, 401));
    }
    return Promise.resolve(lookups(path) ?? page([]));
  }, '', new Map(), user);
  await s.started;
  s.node('username').value = 'purchasing';
  s.node('password').value = 'wrong';
  await s.node('login').fire('submit');
  assert.equal(s.node('password').value, '', 'cleared after a refused sign-in');
  assert.equal(s.node('login-note').textContent, 'Wrong user name or password');

  s.node('password').value = 'right';
  await s.node('login').fire('submit');
  assert.equal(s.node('password').value, '', 'cleared after a sign-in that worked');
  assert.equal(s.node('app').hidden, false);

  s.node('password').value = 'typed while signed in';
  await s.node('sign-out').fire('click');
  assert.equal(s.node('password').value, '', 'the sign-in form comes back empty');
});

test("a refresh started by the earlier session stops and leaves the next account's screen unchanged", async () => {
  const user = {name: 'purchasing'};
  const calls = [], held = [];
  let hold = false;
  const s = load('Orders.html', (path, options) => {
    const auth = options?.headers?.get('Authorization');
    calls.push(`${auth} ${path}`);
    if (path === '/api/auth/login') return Promise.resolve(json({accessToken: 'token-' + user.name}));
    if (hold && auth === 'Bearer token' && path.startsWith('/api/purchase-orders')) {
      return new Promise(resolve => held.push(() => resolve(path.startsWith('/api/purchase-orders?') ? page([draftOrder(5)]) : json(draftOrder(5)))));
    }
    if (path === '/api/purchase-orders/5') return Promise.resolve(json(draftOrder(5)));
    if (path.startsWith('/api/purchase-orders')) return Promise.resolve(page(auth === 'Bearer token' ? [draftOrder(5)] : []));
    return Promise.resolve(lookups(path) ?? page([]));
  }, '', undefined, user);
  await s.started;
  await s.run('pick(5)');

  // purchasing presses Refresh; its answers are still on their way when it signs out and admin signs in.
  hold = true;
  s.node('refresh').fire('click');
  await tick();
  assert.ok(held.length > 0, 'the refresh is waiting');
  await signInAs(s, user, 'admin');
  await tick();
  const screenNow = () => ({list: s.node('list').children.length, lines: s.node('lines').children.length, detail: s.node('detail-body').hidden,
    current: s.run('current'), notice: s.node('notice').textContent, refreshNotice: s.node('refresh-notice').textContent,
    failed: s.node('refresh').dataset.failed, retry: s.node('retry').hidden});
  const before = screenNow(), sent = calls.length;

  for (const release of held) release();
  await tick(); await tick();

  assert.deepEqual(screenNow(), before);
  assert.equal(s.node('list').children.length, 0, "admin's list stays admin's (empty)");
  assert.deepEqual(calls.slice(sent), [], 'the old refresh sends nothing more, not even under the new account');
});
