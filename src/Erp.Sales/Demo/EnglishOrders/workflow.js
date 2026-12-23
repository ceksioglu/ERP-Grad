import { matchesFinanceWrite } from '/finance/model.js';
import { salesRoute, validKey } from '/routes.js';
import { matchesShipmentWrite, validShipmentId } from '/shipment.js';
import { canRecoverLegacyPending, createWriteFlight, preparePendingAttempt, retainPending } from '/write-state.js';

const pendingStore = 'erp-o2c.pending.v1';
const labels = {
  create: 'New draft order',
  add: 'Add line item',
  edit: 'Edit line item',
  remove: 'Remove line item',
  confirm: 'Confirm order',
  'prepare-shipment': 'Prepare numbered shipment',
  'complete-shipment': 'Complete numbered shipment',
  'reassign-shipment': 'Change responsible employee',
  invoice: 'Issue customer invoice',
  payment: 'Record payment',
};
const successText = {
  create: 'Draft order created.', add: 'Line item added.', edit: 'Line item updated.',
  remove: 'Line item removed.', confirm: 'Order confirmed.',
  'prepare-shipment': 'Shipment prepared. Stock has not moved.',
  'complete-shipment': 'Shipment completed. Stock was posted once.',
  'reassign-shipment': 'Shipment responsibility changed. Stock has not moved.',
  invoice: 'Invoice issued in the ERP.', payment: 'Payment recorded in the ERP. No funds were transferred.',
};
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
  let userId = null, employee = null, roleAdmin = false;
  let writeContext = null;
  let permitted = false;
  let pending = null;
  const flight = createWriteFlight();
  const busy = () => flight.busy();
  let refreshControls = () => {};
  const available = () => permitted && userId !== null && writeContext !== null && !hasForeignPending(userId);
  const retryable = () => available() && canRecoverLegacyPending(pending, userId, employee, writeContext);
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
    launcher.hidden = true;
    launcher.disabled = true;
    refreshControls();
  }
  function close() {
    if (busy()) return;
    if (dialog.open) dialog.close();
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
      feedback('The previous request could not be verified. Retry only this operation with its original key.', () => reviewPending());
    } else if (pending) {
      feedback('The ERP connection or original operation could not be verified. Retrying is disabled. Check the ERP history and receipt before creating a new record in the shared app. If the outcome is unclear, stop and ask the demo operator. ' + pendingReference());
    } else if (hasForeignPending(userId)) {
      feedback('This tab contains an unverified operation from another account. Sign in to that account to resolve it.');
    } else {
      feedback('No pending operation for this account in this tab. Use the shared ERP app for new work.');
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
  function reviewPending() {
    if (!retryable() || busy()) return;
    title.textContent = labels[pending.type];
    fields.replaceChildren(elem('p', 'The submitted values and operation key will not change. If the ERP already completed the request, it will return the existing result.', 'muted'));
    submit.textContent = 'Retry the same request';
    showMessage('');
    submit.disabled = false;
    if (!dialog.open) dialog.showModal();
  }
  form.addEventListener('submit', async event => {
    event.preventDefault();
    if (busy() || !retryable()) return;
    let hadUncertainOutcome;
    try {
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
  return {
    setUser, clearUser, actions: () => null, invalidateConnection, permitted: () => permitted,
    canReconnect: () => !busy() && !pending && !hasForeignPending(userId),
    canWrite: () => false,
    context: () => writeContext,
    employeeId: () => employee,
    isAdmin: () => roleAdmin,
    openShipment: () => {},
    openFinance: () => {},
    onControlsChanged: cb => { refreshControls = cb; },
    syncButtons: () => {
      for (const control of document.querySelectorAll('.write-actions button')) control.disabled = !available() || Boolean(pending) || busy();
    },
  };
}
