import { invoiceBalance, invoiceCommand, lineProgress, matchesFinanceWrite, paymentCommand } from '/finance/model.js';
import { displayDate, displayMoney, displayNumber } from '/model.js';
import { maxId, salesRoute, validKey } from '/routes.js';
import { canCompleteShipment, canReassignShipment, matchesShipmentWrite, shipmentPath, validShipmentId } from '/shipment.js';
import { createWriteFlight, preparePendingAttempt, retainPending } from '/write-state.js';

const pendingStore = 'erp-o2c.pending.v1';
const labels = {
  create: ['New draft order', 'Create draft'],
  add: ['Add line item', 'Add line'],
  edit: ['Edit line item', 'Save changes'],
  remove: ['Remove line item', 'Remove line'],
  confirm: ['Confirm order', 'Confirm order'],
  'prepare-shipment': ['Prepare numbered shipment', 'Prepare shipment'],
  'complete-shipment': ['Complete numbered shipment', 'Post stock and complete'],
  'reassign-shipment': ['Change responsible employee', 'Save responsible employee'],
  invoice: ['Issue customer invoice', 'Save invoice'],
  payment: ['Record payment', 'Save payment'],
};
const successText = {
  create: 'Draft order created.', add: 'Line item added.', edit: 'Line item updated.',
  remove: 'Line item removed.', confirm: 'Order confirmed.',
  'prepare-shipment': 'Shipment prepared. Stock has not moved.',
  'complete-shipment': 'Shipment completed. Stock was posted once.',
  'reassign-shipment': 'Shipment responsibility changed. Stock has not moved.',
  invoice: 'Invoice issued in the ERP.', payment: 'Payment recorded in the ERP. No funds were transferred.',
};
const orderPath = id => `/api/sales-orders/${id}`;
function localToday() {
  const d = new Date();
  return [d.getFullYear(), d.getMonth() + 1, d.getDate()].map(x => String(x).padStart(2, '0')).join('-');
}
function elem(tag, text = '', cls) {
  const e = document.createElement(tag);
  e.textContent = text;
  if (cls) e.className = cls;
  return e;
}
function getPending(userId) {
  try {
    const raw = JSON.parse(sessionStorage.getItem(pendingStore));
    if (raw?.userId === userId && validKey(raw.key) && salesRoute(raw.method, raw.path) === raw.type) return raw;
  } catch { /* storage may be unavailable */ }
  return null;
}
function hasForeignPending(userId) {
  try {
    const raw = JSON.parse(sessionStorage.getItem(pendingStore));
    return raw && raw.userId !== userId && validKey(raw.key) && salesRoute(raw.method, raw.path) === raw.type;
  } catch { return false; }
}

export function workflow({ request, onSuccess, onExpired, onConnectionChanged, onConfirmedPayment }) {
  const launcher = document.getElementById('new-order');
  const banner = document.getElementById('write-feedback');
  const dialog = document.getElementById('write-dialog');
  const form = document.getElementById('write-form');
  const title = document.getElementById('write-title');
  const fields = document.getElementById('write-fields');
  const message = document.getElementById('write-message');
  const closeBtn = document.getElementById('write-close');
  const submit = document.getElementById('write-submit');
  let userId = null, employee = null, roleAdmin = false, directoryRequest = null;
  let writeContext = null;
  let permitted = false;
  let chosen = null;
  let pending = null;
  const flight = createWriteFlight();
  const busy = () => flight.busy();
  let refreshControls = () => {};
  const available = () => permitted && userId !== null && writeContext !== null && !hasForeignPending(userId);
  const retryable = () => available() && pending?.context === writeContext;
  const feedback = (text, action = null) => {
    banner.replaceChildren();
    banner.hidden = !text;
    if (!text) return;
    banner.append(elem('p', text));
    if (action) banner.append(button('Retry the same request', action));
  };
  const showMessage = text => {
    message.textContent = text;
    message.hidden = !text;
  };
  const button = (text, action, className = 'button ghost') => {
    const node = elem('button', text, className);
    node.type = 'button';
    node.addEventListener('click', action);
    return node;
  };
  function update() {
    launcher.hidden = !permitted;
    launcher.disabled = !available() || Boolean(pending) || busy();
    refreshControls();
  }
  function close() {
    if (busy()) return;
    directoryRequest?.abort();
    directoryRequest = null;
    if (dialog.open) dialog.close();
    chosen = null;
    form.reset();
    fields.replaceChildren();
    showMessage('');
  }
  function pendingReference() {
    let name = pending.orderId ? 'Order #' + pending.orderId : '';
    try {
      const body = JSON.parse(pending.body ?? '{}');
      if (!name && pending.type === 'create') name = body.orderNo || '';
      if (pending.type === 'invoice' && body.invoiceNo) name += ' · Invoice ' + body.invoiceNo;
      if (pending.type === 'payment' && body.paymentNo) {
        const invoiceId = /\/invoices\/(\d+)\/payments$/.exec(pending.path)?.[1];
        if (invoiceId) name += ' · Invoice #' + invoiceId;
        name += ' · Payment ' + body.paymentNo;
      }
    } catch { /* older queue record */ }
    return [name, 'Operation: ' + pending.key].filter(Boolean).join(' · ');
  }
  function informPending() {
    if (pending && retryable()) {
      feedback('The previous request could not be verified. Retry it with the same key before creating another record.', () => reviewPending());
    } else if (pending) {
      feedback('The ERP connection changed or could not be verified. Retrying is disabled. Check the ERP record before starting a new action. ' + pendingReference());
    } else if (hasForeignPending(userId)) {
      feedback('This tab contains an unverified operation from another account. Sign in to that account to resolve it.');
    }
  }
  function invalidateConnection(expectedContext) {
    if (!expectedContext || writeContext !== expectedContext) return;
    writeContext = null;
    informPending();
    onConnectionChanged?.();
    update();
  }
  function syncStorage() {
    try {
      if (pending) sessionStorage.setItem(pendingStore, JSON.stringify(pending));
      else sessionStorage.removeItem(pendingStore);
      return true;
    } catch { return false; }
  }
  function setUser(profile, context) {
    if (!profile || !Number.isInteger(profile.userId) || !Array.isArray(profile.roles)) return;
    userId = profile.userId;
    employee = validShipmentId(profile.employeeId) ? profile.employeeId : null;
    roleAdmin = profile.roles.includes('Admin');
    writeContext = validKey(context) ? context : null;
    permitted = profile.roles.some(role => role === 'Sales' || role === 'Admin');
    pending = getPending(userId);
    informPending();
    update();
  }
  function clearUser() {
    flight.reset();
    submit.disabled = false;
    closeBtn.disabled = false;
    permitted = false;
    userId = null;
    employee = null;
    roleAdmin = false;
    writeContext = null;
    pending = null; // The tab's unresolved action, if any, is kept separately without login data.
    close();
    feedback('');
    update();
  }
  function input(name, label, attrs, required = true) {
    const wrap = elem('label', '', 'write-field');
    const node = elem('input');
    node.name = name;
    node.required = required;
    for (const [k,v] of Object.entries(attrs)) {
      if (k === 'value') node.value = v;
      else node.setAttribute(k,v);
    }
    wrap.append(elem('span',label), node);
    fields.append(wrap);
  }
  const int = value => ({ type: 'number', min: '1', max: String(maxId), step: '1', value });
  const decimal = (value, min, max, step) => ({ type: 'number', min, max, step, value });
  function pickEmployee() {
    const wrap = elem('div', '', 'write-field full');
    const searchLabel = elem('label', 'Search active employees');
    const search = elem('input');
    search.type = 'search';
    search.maxLength = 60;
    search.placeholder = 'Name or employee number';
    searchLabel.append(search);
    const info = elem('p', '', 'muted');
    info.setAttribute('role', 'status');
    const label = elem('label', 'Responsible employee');
    const picker = elem('select');
    picker.name = 'responsibleEmployeeId';
    picker.required = true;
    label.append(picker);
    const prompt = txt => {
      const entry = elem('option', txt);
      entry.value = '';
      picker.replaceChildren(entry);
    };
    const load = async () => {
      directoryRequest?.abort();
      const local = new AbortController();
      directoryRequest = local;
      const context = writeContext;
      const term = search.value.trim();
      const params = new URLSearchParams({ pageSize: '12', ...(term ? { search: term } : {}) });
      prompt('Loading active employees…');
      picker.disabled = true;
      submit.disabled = true;
      info.textContent = '';
      try {
        const people = await request('/api/employees?' + params, { signal: local.signal, context });
        if (directoryRequest !== local || !fields.contains(wrap)) return;
        if (!Array.isArray(people?.items)) throw new Error('The directory response could not be verified.');
        const active = people.items.filter(row => row?.isActive === true && validShipmentId(row.employeeId)
          && [row.employeeNo, row.firstName, row.lastName].every(value => typeof value === 'string' && value.length));
        prompt(active.length ? 'Select responsible employee' : 'No active employees found');
        for (const row of active) {
          const option = elem('option', row.employeeNo + ' · ' + row.firstName + ' ' + row.lastName);
          option.value = row.employeeId;
          picker.append(option);
        }
        picker.disabled = !active.length;
        submit.disabled = !active.length || !available();
        info.textContent = (Number(people.total) > active.length ? 'More results exist. Narrow the search. ' : '')
          + 'Active employees shown. The ERP verifies Sales or Admin access and account eligibility when you save.';
      } catch (error) {
        if (directoryRequest !== local || error.name === 'AbortError') return;
        if (error.status === 401) return onExpired();
        prompt('Directory unavailable');
        info.textContent = error.message;
      }
    };
    const searchBtn = button('Search employees', () => void load());
    search.addEventListener('keydown', event => {
      if (event.key === 'Enter') { event.preventDefault(); void load(); }
    });
    wrap.append(searchLabel, searchBtn, label, info);
    fields.append(wrap);
    return load;
  }
  function reviewPending() {
    if (!retryable() || busy()) return;
    chosen = null;
    title.textContent = labels[pending.type][0];
    fields.replaceChildren(elem('p', 'The submitted values and operation key will not change. If the ERP already completed the request, it will return the existing result.', 'muted'));
    submit.textContent = 'Retry the same request';
    showMessage('');
    submit.disabled = false;
    if (!dialog.open) dialog.showModal();
  }
  function open(type, order, line) {
    if (!available() || pending || busy()) return;
    chosen = { type, order, line };
    title.textContent = labels[type][0];
    submit.textContent = labels[type][1];
    fields.replaceChildren();
    showMessage('');
    const today = localToday();
    let loadEmployees;
    if (type !== 'create') fields.append(elem('p', order.orderNo ?? `Order #${order.orderId}`, 'muted full'));
    if (type === 'create') {
      input('orderNo', 'Order number', { maxlength: '24' });
      input('customerId', 'Customer ID', int(''));
      input('orderedOn', 'Order date', { type: 'date', value: today });
      input('currencyCode', 'Currency (3 letters)', { pattern: '[A-Za-z]{3}', maxlength: '3', value: 'TRY' });
    }
    if (type === 'add' || type === 'edit') {
      input('itemId', 'Item ID', int(line?.itemId ?? ''));
      input('quantity', 'Quantity', decimal(line?.quantity ?? '1', '0.001', '999999999.999', '0.001'));
      input('unitPrice', 'Unit price', decimal(line?.unitPrice ?? '0', '0', '9999999999.99', '0.01'));
      input('taxRate', 'VAT rate (%)', decimal(line?.taxRate ?? '20', '0', '100', '0.01'));
    }
    if (type === 'confirm') fields.append(elem('p', 'Order lines cannot be edited after confirmation. Continue?', 'full'));
    if (type === 'remove') fields.append(elem('p', `Line ${line.lineNo} will be removed. Continue?`, 'full'));
    if (type === 'prepare-shipment') {
      const progress = lineProgress(line);
      const limit = progress?.remainingToShipQuantity ?? line.quantity;
      fields.append(elem('p', 'Prepare a numbered document for a non-serialized line. No inventory moves until the person assigned below completes it.', 'full'));
      input('locationId', 'Stock location ID', int(''));
      input('quantity', 'Prepared quantity', decimal(String(Math.min(1, limit)), '0.001', String(limit), '0.001'));
      loadEmployees = pickEmployee();
    }
    if (type === 'complete-shipment') {
      const lineProgressDate = lineProgress(order.lines.find(item => item.orderLineId === line.orderLineId))?.shipmentDate ?? today;
      fields.append(elem('p', `${line.shipmentNumber} · up to ${displayNumber(line.preparedQuantity)} units. This posts inventory and finishes the existing document.`, 'full'));
      input('quantity', 'Actual shipped quantity', decimal(String(line.preparedQuantity), '0.001', String(line.preparedQuantity), '0.001'));
      input('shippedOn', 'Shipment date', { type: 'date', min: lineProgressDate, max: lineProgressDate, value: lineProgressDate });
    }
    if (type === 'reassign-shipment') {
      fields.append(elem('p', `${line.shipmentNumber} · current responsible employee #${line.responsibleEmployeeId}. Changing this person does not move stock.`, 'full'));
      loadEmployees = pickEmployee();
    }
    if (type === 'invoice') {
      fields.append(elem('p', 'Enter quantities only for the lines you want to invoice. The ERP validates shipped quantities available to invoice and VAT for the chosen date.', 'full'));
      input('invoiceNo', 'Invoice number', { maxlength: '24' });
      input('issuedOn', 'Invoice date', { type: 'date', min: order.orderedOn, max: today, value: today });
      input('dueOn', 'Due date', { type: 'date', min: order.orderedOn, value: today });
      for (const item of order.lines) {
        const progress = lineProgress(item);
        if (progress && !progress.canInvoice) continue;
        input('billed-' + item.orderLineId,
          `Line ${item.lineNo} · Item #${item.itemId} · ${progress ? 'ready to invoice ' + displayNumber(progress.availableToInvoiceQuantity) : 'invoiceable count unavailable'}`,
          { type: 'text', inputmode: 'decimal', maxlength: '13' }, false);
      }
    }
    if (type === 'payment') {
      const invoice = line;
      const balance = invoiceBalance(invoice);
      if (balance) fields.append(elem('p', `Outstanding when loaded: ${displayMoney(balance.balanceDue, invoice.currencyCode)}. The ERP checks the latest balance when you save.`, 'full'));
      fields.append(elem('p', `Invoice ${invoice.invoiceNo} (#${invoice.invoiceId}) · Total ${displayMoney(invoice.totalAmount, invoice.currencyCode)}. Record only payments already received. This action does not transfer funds.`, 'full'));
      input('paymentNo', 'Payment reference', { maxlength: '32' });
      input('paidOn', 'Payment date', { type: 'date', min: invoice.issuedOn, max: today, value: today });
      input('amount', `Payment amount (${invoice.currencyCode})`, { type: 'text', inputmode: 'decimal', maxlength: '13' });
    }
    submit.disabled = false;
    dialog.showModal();
    if (loadEmployees) void loadEmployees();
  }
  function actions(order, line = null) {
    const box = elem('div', '', 'write-actions');
    const buttons = [];
    if (permitted && line && order.status === 'DRAFT') {
      buttons.push(button('Edit', () => open('edit', order, line)), button('Remove', () => open('remove', order, line)));
    } else if (permitted && line && order.status === 'CONFIRMED') {
      if (lineProgress(line)?.canShip !== false) buttons.push(button('Prepare shipment', () => open('prepare-shipment', order, line)));
    } else if (permitted && !line && order.status === 'DRAFT') {
      buttons.push(button('Add line', () => open('add', order)));
      if (order.lines.length) buttons.push(button('Confirm order', () => open('confirm', order), 'button primary'));
    }
    for (const node of buttons) {
      node.disabled = !available() || Boolean(pending) || busy();
      box.append(node);
    }
    return buttons.length ? box : null;
  }
  function capture() {
    const { type, order, line } = chosen;
    const data = new FormData(form);
    const val = k => String(data.get(k) ?? '').trim();
    let method = 'POST', path = order ? orderPath(order.orderId) : '/api/sales-orders', body;
    switch(type) {
      case 'create':
        body = { orderNo: val('orderNo'), customerId: Number(val('customerId')), orderedOn: val('orderedOn'), currencyCode: val('currencyCode').toUpperCase() };
        break;
      case 'add':
      case 'edit':
        path += '/lines';
        if (type === 'edit') { method = 'PUT'; path += '/' + line.orderLineId; }
        body = { itemId: Number(val('itemId')), quantity: Number(val('quantity')), unitPrice: Number(val('unitPrice')), taxRate: Number(val('taxRate')) };
        break;
      case 'remove':
        method = 'DELETE'; path += '/lines/' + line.orderLineId;
        break;
      case 'confirm':
        path += '/confirmation'; body = {}; break;
      case 'invoice':
        ({ path, body } = invoiceCommand(order, val, localToday()));
        break;
      case 'payment':
        ({ path, body } = paymentCommand(order, line, val, localToday()));
        break;
      case 'prepare-shipment':
        path = shipmentPath(order.orderId);
        body = { orderLineId: line.orderLineId, locationId: Number(val('locationId')),
          responsibleEmployeeId: Number(val('responsibleEmployeeId')), quantity: Number(val('quantity')) };
        break;
      case 'complete-shipment':
        path = shipmentPath(order.orderId, line.documentId) + '/completion';
        body = { quantity: Number(val('quantity')), shippedOn: val('shippedOn') };
        break;
      case 'reassign-shipment':
        path = shipmentPath(order.orderId, line.documentId) + '/responsibility';
        body = { responsibleEmployeeId: Number(val('responsibleEmployeeId')) };
        break;
    }
    return { type, method, path, body: body === undefined ? undefined : JSON.stringify(body), orderId: order?.orderId ?? null, userId, actorEmployeeId: employee, key: crypto.randomUUID(), uncertain: false, context: writeContext };
  }
  form.addEventListener('submit', async event => {
    event.preventDefault();
    if (busy() || !available() || (pending && !retryable())) return;
    let hadUncertainOutcome;
    try {
      if (!pending) {
        if (!chosen) return;
        pending = capture();
      }
      const prepared = preparePendingAttempt(pending);
      hadUncertainOutcome = prepared.hadUncertainOutcome;
      pending = prepared.saved;
      if (!syncStorage()) {
        if (!hadUncertainOutcome) pending = null;
        showMessage('This tab cannot store the operation key. To prevent a duplicate, the request was not sent.');
        return;
      }
    } catch (error) {
      showMessage(error instanceof Error && error.message ? error.message : 'A safe operation key could not be generated. The request was not sent.');
      return;
    }
    const attempt = flight.begin();
    if (attempt === null) return;
    update();
    submit.disabled = true;
    closeBtn.disabled = true;
    showMessage('Verifying the ERP operation…');
    const sent = pending;
    const finish = () => {
      if (!flight.finish(attempt)) return false;
      submit.disabled = !available();
      closeBtn.disabled = false;
      update();
      return true;
    };
    try {
      const result = await request(sent.path, { method: sent.method, body: sent.body, key: sent.key, context: sent.context });
      if (!flight.owns(attempt) || pending !== sent) return;
      if (!matchesFinanceWrite(sent, result) || !matchesShipmentWrite(sent, result)) throw new Error('The ERP response did not match the request. Verify the outcome before creating another record.');
      if (sent.type === 'payment') onConfirmedPayment?.(sent.orderId, sent.context, result.payment);
      pending = null;
      syncStorage();
      feedback(matchesShipmentWrite(sent, result) && sent.type.endsWith('-shipment')
        ? `${result.shipmentNumber} (document #${result.documentId}). ${successText[sent.type]}`
        : successText[sent.type]);
      finish();
      close();
      try { await onSuccess(sent.orderId ?? result.orderId, sent.type, result); } catch { /* refresh has its own feedback */ }
    } catch (error) {
      if (!flight.owns(attempt) || pending !== sent) return;
      if (error.status === 401) {
        onExpired();
      } else if (error.code === 'write_context_changed') {
        writeContext = null;
        if (!hadUncertainOutcome) {
          pending = null;
          syncStorage();
        }
        informPending();
        onConnectionChanged?.();
        submit.textContent = 'Retry disabled';
        fields.replaceChildren();
        showMessage('The ERP connection changed. This request was not sent to the new connection.');
      } else if (retainPending(hadUncertainOutcome, error.status, error.code)) {
        informPending();
        fields.replaceChildren(elem('p', 'The outcome is unknown. Retry with the same key and unchanged values.', 'full'));
        submit.textContent = 'Retry the same request';
        showMessage(error.message);
      } else {
        pending = null;
        syncStorage();
        feedback('');
        showMessage(error.message);
      }
    } finally {
      finish();
    }
  });
  dialog.addEventListener('cancel', event => {
    event.preventDefault();
    close();
  });
  closeBtn.addEventListener('click', close);
  launcher.addEventListener('click', () => open('create'));
  return {
    setUser, clearUser, actions, invalidateConnection, permitted: () => permitted,
    canReconnect: () => !busy() && !pending && !hasForeignPending(userId),
    canWrite: () => available() && !pending && !busy(),
    context: () => writeContext,
    employeeId: () => employee,
    isAdmin: () => roleAdmin,
    openShipment: (type, order, doc) => {
      if (doc?.orderId !== order.orderId) return;
      if (type === 'complete-shipment' && canCompleteShipment(doc, employee)) open(type, order, doc);
      if (type === 'reassign-shipment' && canReassignShipment(doc, employee, roleAdmin)) open(type, order, doc);
    },
    openFinance: (type, order, invoice) => {
      if (type === 'invoice' && order.status === 'CONFIRMED' && order.lines.length) open(type, order);
      if (type === 'payment' && invoice?.orderId === order.orderId && invoice.status === 'ISSUED') open(type, order, invoice);
    },
    onControlsChanged: cb => { refreshControls = cb; },
    syncButtons: () => {
      for (const control of document.querySelectorAll('.write-actions button')) control.disabled = !available() || Boolean(pending) || busy();
    },
  };
}
