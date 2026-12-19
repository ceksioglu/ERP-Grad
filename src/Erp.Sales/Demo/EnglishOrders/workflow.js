import { invoiceBalance, invoiceCommand, lineProgress, matchesFinanceWrite, paymentCommand } from '/finance/model.js';
import { displayDate, displayMoney, displayNumber } from '/model.js';
import { maxId, salesRoute, validKey } from '/routes.js';
import { createWriteFlight, preparePendingAttempt, retainPending } from '/write-state.js';

const pendingStore = 'erp-o2c.pending.v1';
const labels = {
  create: ['New draft order', 'Create draft'],
  add: ['Add line item', 'Add line'],
  edit: ['Edit line item', 'Save changes'],
  remove: ['Remove line item', 'Remove line'],
  confirm: ['Confirm order', 'Confirm order'],
  ship: ['Record standard shipment', 'Save shipment'],
  invoice: ['Issue customer invoice', 'Save invoice'],
  payment: ['Record payment', 'Save payment'],
};
const successText = {
  create: 'Draft order created.', add: 'Line item added.', edit: 'Line item updated.',
  remove: 'Line item removed.', confirm: 'Order confirmed.', ship: 'Standard shipment recorded.',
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
  let userId = null;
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
    if (type === 'ship') {
      const progress = lineProgress(line);
      const shipDate = progress?.shipmentDate ?? today;
      fields.append(elem('p', `Line ${line.lineNo} · Item #${line.itemId} · ERP shipment date: ${displayDate(shipDate)}. Standard shipments for non-serialized items only.`, 'full'));
      if (!progress) fields.append(elem('p', 'Remaining shippable quantity is not provided by this ERP. Available stock and quantity are checked on save.', 'muted full'));
      input('locationId', 'Stock location ID', int(''));
      input('quantity', 'Shipment quantity', decimal(String(Math.min(1, progress?.remainingToShipQuantity ?? line.quantity)),
        '0.001', String(progress?.remainingToShipQuantity ?? line.quantity), '0.001'));
      input('shippedOn', 'Shipment date', { type: 'date', min: shipDate, max: shipDate, value: shipDate });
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
  }
  function actions(order, line = null) {
    const box = elem('div', '', 'write-actions');
    const buttons = [];
    if (permitted && line && order.status === 'DRAFT') {
      buttons.push(button('Edit', () => open('edit', order, line)), button('Remove', () => open('remove', order, line)));
    } else if (permitted && line && order.status === 'CONFIRMED') {
      if (lineProgress(line)?.canShip !== false) buttons.push(button('Ship', () => open('ship', order, line)));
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
      case 'ship':
        path += '/shipments'; body = { orderLineId: line.orderLineId, locationId: Number(val('locationId')), quantity: Number(val('quantity')), shippedOn: val('shippedOn') };
        break;
    }
    return { type, method, path, body: body === undefined ? undefined : JSON.stringify(body), orderId: order?.orderId ?? null, userId, key: crypto.randomUUID(), uncertain: false, context: writeContext };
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
      if (!matchesFinanceWrite(sent, result)) throw new Error('The ERP response did not match the request. Verify the outcome before creating another record.');
      if (sent.type === 'payment') onConfirmedPayment?.(sent.orderId, sent.context, result.payment);
      pending = null;
      syncStorage();
      feedback(sent.type === 'ship'
        ? `Shipment #${result.shipmentId} recorded · stock movement #${result.movementId} · ${displayNumber(result.quantity)} unit(s).`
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
