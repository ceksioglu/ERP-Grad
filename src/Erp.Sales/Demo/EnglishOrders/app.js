import { rememberConfirmedPayment, restoreConfirmedPayment } from '/confirmed-payment.js';
import { withRequestDeadline } from '/request-deadline.js';
import { accountIdentity, decodePage, displayDate, displayMoney, displayNumber, forgetOrder, loginFailureMessage, pagePath, rememberOrder, restoreOrder, salesAccessNotice, statusLabel } from '/model.js';
import { lineProgress } from '/finance/model.js';
import { workflow } from '/workflow.js';
import { financeView } from '/finance/view.js';
import { shipmentActions, rememberShipment, restoreShipment } from '/shipment.js';
import { shipmentView } from '/shipment-view.js';

const $ = id => document.getElementById(id);
const ui = Object.fromEntries([
  'login-view','login-form','username','password','login-message','login-submit','workspace','workspace-title',
  'user-pill','logout','refresh','list-summary','list-feedback','order-list','pager','previous','next','page-count',
  'detail-panel','detail-title','detail-badge','detail-feedback','order-detail','sales-access',
].map(id => [id, $(id)]));

const state = {
  token: null, epoch: 0, page: 1, next: null, pageSize: 8, items: [], selectedId: null,
  loadingPage: false, loginRequest: null, listRequest: null, detailRequest: null, expiry: null,
  identity: null, accessRequest: null, accessStatus: 'idle',
};

function el(tag, text = '', className) {
  const element = document.createElement(tag);
  element.textContent = text;
  if (className) element.className = className;
  return element;
}

function setNotice(container, title, description, { retry, retryLabel = 'Try again', busy } = {}) {
  container.replaceChildren();
  container.hidden = !title;
  if (!title) return;
  if (busy) {
    const spinner = el('div', '', 'spinner');
    spinner.setAttribute('aria-hidden', 'true');
    container.append(spinner);
  }
  container.append(el('h3', title), el('p', description, 'muted'));
  if (retry) {
    const button = el('button', retryLabel, 'button ghost');
    button.type = 'button';
    button.addEventListener('click', retry);
    container.append(button);
  }
}

function badge(value) {
  const [label, style] = statusLabel(value);
  return el('span', label, `badge status-${style}`);
}

function clearDetails() {
  financeUi.detach();
  shipmentUi.detach();
  state.detailRequest?.abort();
  state.detailRequest = null;
  state.selectedId = null;
  ui['detail-title'].textContent = 'Order details';
  ui['detail-badge'].replaceChildren();
  ui['order-detail'].replaceChildren();
  ui['order-detail'].hidden = true;
  setNotice(ui['detail-feedback'], 'Select an order', 'Select an order from the list to view its details and line items.');
}

function loginMessage(message) {
  ui['login-message'].textContent = message;
  ui['login-message'].hidden = !message;
}

function endSession(message = '', { forgetSelection = false } = {}) {
  if (forgetSelection) forgetOrder(tabStorage(), state.identity);
  state.identity = null;
  state.accessStatus = 'idle';
  writeUi.clearUser();
  state.epoch++;
  for (const action of ['loginRequest', 'listRequest', 'detailRequest', 'accessRequest']) {
    state[action]?.abort();
    state[action] = null;
  }
  clearTimeout(state.expiry);
  Object.assign(state, { token: null, expiry: null, items: [], selectedId: null, page: 1, next: null, loadingPage: false });
  ui['order-list'].replaceChildren();
  ui['list-feedback'].replaceChildren();
  clearDetails();
  ui.workspace.hidden = true;
  ui['user-pill'].textContent = '';
  ui['user-pill'].hidden = true;
  ui.logout.hidden = true;
  ui['login-view'].hidden = false;
  ui['login-form'].reset();
  ui['login-submit'].disabled = false;
  loginMessage(message);
  ui.username.focus();
}

const connectionText = 'The ERP service is unavailable. Check that it is running and try again.';
async function request(path, { signal, body, method = body !== undefined ? 'POST' : 'GET', key, context } = {}) {
  const headers = { Accept: 'application/json' };
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (state.token && path !== '/api/auth/login') headers.Authorization = 'Bearer ' + state.token;
  if (key) headers['Idempotency-Key'] = key;
  if (context) headers['X-ERP-Write-Context'] = context;
  let response, data;
  try {
    ({ response, data } = await withRequestDeadline(async requestSignal => {
      const response = await fetch(path, { method, headers, body, signal: requestSignal, cache: 'no-store' });
      const data = await response.json().catch(error => {
        if (requestSignal.aborted) throw error;
        return null;
      });
      return { response, data };
    }, signal));
  } catch (error) {
    if (error.name === 'AbortError' || error.code === 'request_timeout') throw error;
    throw new Error(connectionText);
  }
  if (response.ok && data) return data;
  const fieldError = data?.errors && Object.values(data.errors).flat().find(x => typeof x === 'string');
  const error = new Error(
    response.status >= 500 ? connectionText
      : response.status === 404 ? (path.includes('/shipment-documents') ? 'Shipment document not found on this order.' : 'Order or order line not found.')
      : response.status === 403 ? 'You are not authorized to perform this action.'
      : fieldError || data?.title || 'The request could not be completed. Please try again.',
  );
  error.status = response.ok ? null : response.status;
  error.code = data?.code;
  if (method === 'GET' && context && error.code === 'write_context_changed') writeUi.invalidateConnection(context);
  throw error;
}

function tabStorage() {
  try { return window.sessionStorage; } catch { return null; }
}
function renderSalesAccess() {
  const notice = salesAccessNotice(state.accessStatus, state.identity === null || writeUi.canReconnect());
  setNotice(ui['sales-access'], notice?.title, notice?.description, {
    busy: state.accessStatus === 'checking', retry: notice?.retry ? retrySalesAccess : null,
    retryLabel: 'Check ERP connection',
  });
}
function setSalesAccess(status) {
  state.accessStatus = status;
  renderSalesAccess();
}
async function verifySalesAccess({ initial = false } = {}) {
  if (!state.token || state.accessRequest || (!initial && state.identity && !writeUi.canReconnect())) return false;
  const controller = new AbortController();
  state.accessRequest = controller;
  const epoch = state.epoch;
  const current = () => state.epoch === epoch && state.accessRequest === controller;
  let profile = null;
  setSalesAccess('checking');
  try {
    profile = await request('/api/auth/me', { signal: controller.signal });
    if (!current()) return false;
    const identity = accountIdentity(profile);
    if (!identity || !Array.isArray(profile.roles)) {
      setSalesAccess('profile-unavailable');
      return false;
    }
    state.identity = identity;
    writeUi.setUser(profile, null);
    if (!writeUi.permitted()) {
      setSalesAccess('read-only');
      return true;
    }
    if (!initial && !writeUi.canReconnect()) {
      setSalesAccess('connection-unavailable');
      return true;
    }
    const lease = await request('/api/ui-write-context', { signal: controller.signal });
    if (!current()) return false;
    writeUi.setUser(profile, lease?.id);
    setSalesAccess(writeUi.context() ? 'ready' : 'connection-unavailable');
    return true;
  } catch (error) {
    if (!current() || error.name === 'AbortError') return false;
    if (error.status === 401) {
      endSession('Your session could not be verified. Sign in again.');
      return false;
    }
    setSalesAccess(profile ? 'connection-unavailable' : 'profile-unavailable');
    return Boolean(profile);
  } finally {
    if (current()) state.accessRequest = null;
  }
}
async function retrySalesAccess() {
  const previous = state.identity;
  if (!await verifySalesAccess() || !state.token) return;
  // Reopen the selected details once, so dependent finance controls use the verified lease.
  const id = state.selectedId ?? (previous ? null : restoreOrder(tabStorage(), state.identity));
  if (id !== null) await openOrder(id);
}

function onApiFailure(err, container, title, retry) {
  if (err.status === 401) {
    endSession('Your session may have expired. Sign in again.');
  } else {
    setNotice(container, title, err.message, { retry });
  }
}

function updatePager() {
  ui.pager.hidden = state.items.length === 0 && state.page === 1;
  ui.refresh.disabled = state.loadingPage;
  ui.previous.disabled = state.loadingPage || state.page === 1;
  ui.next.disabled = state.loadingPage || state.next == null;
  ui['page-count'].textContent = `Page ${state.page}`;
}

function renderOrders() {
  const list = ui['order-list'];
  list.replaceChildren();
  list.hidden = state.items.length === 0;
  for (const order of state.items) {
    const button = el('button', '', 'order-card');
    button.type = 'button';
    button.setAttribute('aria-pressed', String(order.orderId === state.selectedId));
    const identity = el('div', '', 'order-identity');
    identity.append(el('strong', order.orderNo ?? `#${order.orderId}`), el('span', `${displayDate(order.orderedOn)} · Customer #${order.customerId}`, 'muted'));
    const summary = el('div', '', 'order-tail');
    summary.append(badge(order.status), el('span', '›', 'chevron'));
    button.append(identity, summary);
    button.addEventListener('click', () => openOrder(order.orderId, { focus: true }));
    list.append(button);
  }
}

async function loadPage(page, { restoreId = null, invoiceRestore = null } = {}) {
  if (!state.token) return;
  state.listRequest?.abort();
  const controller = new AbortController();
  const epoch = state.epoch;
  state.listRequest = controller;
  state.loadingPage = true;
  state.items = [];
  state.next = null;
  state.page = page;
  clearDetails();
  renderOrders();
  updatePager();
  ui['list-summary'].textContent = 'ERP records';
  setNotice(ui['list-feedback'], 'Loading orders', 'Fetching records from the ERP service.', { busy: true });
  let pageVerified = false;
  try {
    const data = await request(pagePath(state.pageSize, page), { signal: controller.signal });
    if (state.epoch !== epoch || state.listRequest !== controller) return;
    let decoded;
    try { decoded = decodePage(data, page, state.pageSize); } catch { throw new Error('The ERP service did not return a valid order list.'); }
    pageVerified = true;
    state.items = decoded.items;
    state.next = decoded.nextPage;
    ui['list-summary'].textContent = `${state.items.length} orders on this page · ${decoded.total} total`;
    renderOrders();
    if (state.items.length) setNotice(ui['list-feedback'], '');
    else setNotice(ui['list-feedback'], 'No orders found', 'There are no orders to display on this page.');
  } catch (error) {
    if (error.name === 'AbortError' || state.epoch !== epoch || state.listRequest !== controller) return;
    onApiFailure(error, ui['list-feedback'], 'Could not load orders', () => loadPage(page, { restoreId: state.selectedId ?? restoreId, invoiceRestore }));
  } finally {
    if (state.epoch === epoch && state.listRequest === controller) {
      state.listRequest = null;
      state.loadingPage = false;
      updatePager();
      if (restoreId !== null && state.selectedId === null)
        await openOrder(restoreId, { invoiceRestore: pageVerified ? invoiceRestore : null });
    }
  }
}

function displayDetail(order, invoiceRestore = null) {
  ui['detail-title'].textContent = order.orderNo ?? `Order #${order.orderId}`;
  ui['detail-badge'].replaceChildren(badge(order.status));
  const selectedOrder = state.items.find(entry => entry.orderId === order.orderId);
  if (selectedOrder && selectedOrder.status !== order.status) {
    selectedOrder.status = order.status;
    renderOrders();
  }
  const details = el('div', '', 'detail-body');
  const metadata = el('dl', '', 'metadata');
  for (const [label, value] of [['Order date', displayDate(order.orderedOn)], ['Customer ID', `#${order.customerId}`], ['Currency', order.currencyCode ?? '—']]) {
    const field = el('div');
    field.append(el('dt', label), el('dd', value));
    metadata.append(field);
  }
  details.append(metadata);
  const orderActions = writeUi.actions(order);
  if (orderActions) details.append(orderActions);
  const lineTitle = el('div', '', 'lines-heading');
  lineTitle.append(el('h3', 'Line items'), el('span', String(order.lines.length), 'counter'));
  details.append(lineTitle);
  if (order.lines.length === 0) {
    details.append(el('p', 'This order has no line items.', 'inline-empty muted'));
  } else {
    const frame = el('div', '', 'table-frame');
    frame.tabIndex = 0;
    frame.setAttribute('role', 'region');
    frame.setAttribute('aria-label', 'Order line items');
    const table = el('table');
    const head = el('thead');
    const header = el('tr');
    for (const [index, title] of ['Line', 'Item ID', 'Ordered', 'Shipped', 'Left to ship', 'Ready to invoice', 'Unit price', 'VAT'].entries()) {
      const field = el('th', title, index >= 2 ? 'number' : '');
      field.scope = 'col';
      header.append(field);
    }
    const withActions = writeUi.permitted() && ['DRAFT','CONFIRMED'].includes(order.status);
    if (withActions) {
      const actionHead = el('th', 'Actions');
      actionHead.scope = 'col';
      header.append(actionHead);
    }
    head.append(header);
    table.append(head);
    const lines = el('tbody');
    for (const line of order.lines) {
      const row = el('tr');
      const rate = typeof line.taxRate === 'number' ? displayNumber(line.taxRate) + '%' : '—';
      const p = lineProgress(line);
      const qty = n => p ? displayNumber(n) : '—';
      const values = [line.lineNo, `#${line.itemId}`, displayNumber(line.quantity), qty(p?.shippedQuantity),
        qty(p?.remainingToShipQuantity), qty(p?.availableToInvoiceQuantity), displayMoney(line.unitPrice, order.currencyCode), rate];
      values.forEach((value, i) => row.append(el('td', String(value), i >= 2 ? 'number' : '')));
      if (withActions) {
        const actionCell = el('td');
        const actions = writeUi.actions(order, line);
        if (actions) actionCell.append(actions);
        row.append(actionCell);
      }
      lines.append(row);
    }
    table.append(lines);
    frame.append(table);
    details.append(frame);
    if (order.lines.some(line => !lineProgress(line)))
      details.append(el('p', '— means this ERP does not expose the progress count for that line. The ERP validates each shipment and invoice when saved.', 'finance-inline-note muted'));
  }
  details.append(shipmentUi.attach(order), financeUi.attach(order, invoiceRestore));
  ui['order-detail'].replaceChildren(details);
  ui['order-detail'].hidden = false;
}

async function openOrder(id, { focus = false, invoiceRestore = null } = {}) {
  if (!state.token) return;
  financeUi.detach();
  shipmentUi.detach();
  state.detailRequest?.abort();
  const controller = new AbortController();
  const epoch = state.epoch;
  state.detailRequest = controller;
  state.selectedId = id;
  for (const [index, card] of [...ui['order-list'].children].entries()) {
    card.setAttribute('aria-pressed', String(state.items[index]?.orderId === id));
  }
  ui['order-detail'].hidden = true;
  ui['detail-title'].textContent = state.items.find(order => order.orderId === id)?.orderNo ?? 'Order details';
  ui['detail-badge'].replaceChildren();
  setNotice(ui['detail-feedback'], 'Loading details', 'Fetching order lines from the ERP service.', { busy: true });
  if (focus && matchMedia('(max-width: 800px)').matches) ui['detail-title'].focus();
  try {
    const order = await request(`/api/sales-orders/${id}`, { signal: controller.signal });
    if (state.epoch !== epoch || state.detailRequest !== controller) return;
    if (!Array.isArray(order.lines) || order.orderId !== id) throw new Error('The ERP service did not return valid order details.');
    setNotice(ui['detail-feedback'], '');
    displayDetail(order, invoiceRestore?.isCurrent() ? invoiceRestore : null);
    rememberOrder(tabStorage(), state.identity, id);
  } catch (error) {
    if (error.name === 'AbortError' || state.epoch !== epoch || state.detailRequest !== controller) return;
    if (error.status === 404) forgetOrder(tabStorage(), state.identity, id);
    onApiFailure(error, ui['detail-feedback'], 'Could not load details', () => openOrder(id, { invoiceRestore }));
  }
}

function savedPayment() {
  return restoreConfirmedPayment(tabStorage(), state.identity, writeUi.context());
}

async function restoreSalesScreen(page, restoreId, invoice = null) {
  const saved = savedPayment();
  const targetId = restoreId ?? saved?.orderId ?? null;
  const identity = accountIdentity(state.identity);
  const epoch = state.epoch;
  // A manual refresh carries reference IDs only. Invoice detail and balance must come from fresh bound GETs.
  const invoiceRestore = identity && invoice?.orderId === targetId && invoice.context === writeUi.context()
    ? { ...invoice, receipt: saved?.orderId === targetId && saved.invoiceId === invoice.invoiceId ? saved : null,
        isCurrent: () => state.epoch === epoch && state.identity?.userId === identity.userId
          && state.identity?.userName === identity.userName && state.selectedId === targetId
          && writeUi.context() === invoice.context }
    : null;
  await loadPage(page, { restoreId: targetId, invoiceRestore });
  if (!invoiceRestore && state.epoch === epoch && saved && saved.orderId === targetId && state.selectedId === targetId
    && savedPayment()?.paymentId === saved.paymentId)
    await financeUi.recoverPayment(saved);
}

const writeUi = workflow({
  request,
  onConfirmedPayment: (orderId, context, payment) => {
    if (context === writeUi.context()) rememberConfirmedPayment(tabStorage(), state.identity, context, orderId,
      payment.invoiceId, payment.paymentId);
  },
  onSuccess: async (id, type, result) => {
    const epoch = state.epoch;
    if (shipmentActions.includes(type)) rememberShipment(tabStorage(), state.identity?.userId, writeUi.context(), id, result.documentId);
    if (type === 'create') await loadPage(1);
    if (state.epoch === epoch) await openOrder(id);
    if (state.epoch === epoch) await financeUi.applyResult(id, type, result);
  },
  onExpired: () => endSession('Your session expired. Sign in again to retry the same action.'),
  onConnectionChanged: () => setSalesAccess('connection-unavailable'),
});
const financeUi = financeView({
  request, openWrite: writeUi.openFinance, canWrite: writeUi.canWrite, getContext: writeUi.context,
  onExpired: () => endSession('Your session expired. Sign in to reopen the invoice.'),
});
const shipmentUi = shipmentView({
  request, openWrite: writeUi.openShipment, canWrite: writeUi.canWrite, getContext: writeUi.context,
  employeeId: writeUi.employeeId, isAdmin: writeUi.isAdmin,
  getSavedDocumentId: orderId => restoreShipment(tabStorage(), state.identity?.userId, writeUi.context(), orderId),
  rememberDocument: (orderId, id) => rememberShipment(tabStorage(), state.identity?.userId, writeUi.context(), orderId, id),
  onExpired: () => endSession('Your session expired. Sign in and reopen the shipment document.'),
});
writeUi.onControlsChanged(() => { writeUi.syncButtons(); financeUi.syncButtons(); shipmentUi.syncButtons(); renderSalesAccess(); });

ui['login-form'].addEventListener('submit', async event => {
  event.preventDefault();
  if (state.loginRequest) return;
  const userName = ui.username.value.trim();
  if (!userName || !ui.password.value) {
    loginMessage('Enter your username and password.');
    return;
  }
  const body = JSON.stringify({ userName, password: ui.password.value });
  const controller = new AbortController();
  state.loginRequest = controller;
  ui['login-submit'].disabled = true;
  loginMessage('Signing in…');
  try {
    const result = await request('/api/auth/login', { signal: controller.signal, body });
    if (state.loginRequest !== controller) return;
    if (typeof result.accessToken !== 'string' || !result.accessToken) throw new Error('No session token was received.');
    state.token = result.accessToken;
    state.epoch++;
    ui['login-form'].reset();
    loginMessage('');
    ui['login-view'].hidden = true;
    ui.workspace.hidden = false;
    ui['user-pill'].textContent = userName;
    ui['user-pill'].hidden = false;
    ui.logout.hidden = false;
    ui['workspace-title'].focus();
    const milliseconds = Date.parse(result.expiresAt) - Date.now();
    if (milliseconds > 0 && milliseconds < 2_147_483_647) {
      state.expiry = setTimeout(() => endSession('Your session expired. Sign in again.'), milliseconds);
    }
    await verifySalesAccess({ initial: true });
    if (state.loginRequest !== controller) return;
    await restoreSalesScreen(1, restoreOrder(tabStorage(), state.identity));
  } catch (error) {
    if (error.name === 'AbortError' || state.loginRequest !== controller) return;
    ui.password.value = '';
    loginMessage(loginFailureMessage(error.code, error.message));
    ui.password.focus();
  } finally {
    if (state.loginRequest === controller) {
      state.loginRequest = null;
      ui['login-submit'].disabled = false;
    }
  }
});

ui.logout.addEventListener('click', () => endSession('You have signed out.', { forgetSelection: true }));
ui.refresh.addEventListener('click', () => {
  if (!state.loadingPage) void restoreSalesScreen(state.page, state.selectedId, financeUi.invoiceSelection());
});
ui.previous.addEventListener('click', () => {
  if (!state.loadingPage && state.page > 1) loadPage(state.page - 1);
});
ui.next.addEventListener('click', () => {
  if (!state.loadingPage && state.next !== null) loadPage(state.next);
});
window.addEventListener('pagehide', () => endSession());
