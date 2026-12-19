import { decodePage, displayDate, displayMoney, displayNumber, pagedPath } from '../model.js';
import { idFrom, invoicePath, invoiceBalance, lineProgress, validId, validInvoice, validReceipt } from './model.js';
const money = (value, currency) => displayMoney(value, currency);
function el(tag, text = '', style = '') {
  const node = document.createElement(tag);
  node.textContent = text;
  if (style) node.className = style;
  return node;
}
function button(text, fn, style = 'button ghost') {
  const node = el('button', text, style);
  node.type = 'button';
  node.addEventListener('click', fn);
  return node;
}

function group(label, value, style = '') {
  const node = el('div', '', style);
  node.append(el('dt', label), el('dd', value));
  return node;
}
function invoiceBadge(status) {
  const [label, style] = status === 'ISSUED' ? ['Issued', 'confirmed']
    : status === 'CANCELLED' ? ['Cancelled', 'cancelled'] : [String(status ?? 'Unknown'), 'unknown'];
  return el('span', label, 'badge status-' + style);
}
function heading(title, level, action) {
  const box = el('div', '', 'finance-section-head');
  box.append(el(level, title));
  if (action) box.append(action);
  return box;
}
function paymentLabel(row) {
  return row.paymentType === 'REFUND' ? 'Refund' : row.reversesPaymentId ? 'Reversal' : null;
}

export function financeView({ request, openWrite, canWrite, getContext, onExpired }) {
  let target = null;
  let active = null;
  let selected = null;
  let selectedContext = null;
  let invoicePage = 1;
  let invoiceIntent = 0;
  let panel, output, feedback, lookup, issue, pay, invoices, payments;
  const reads = new Map();
  function cancelRead(node) {
    reads.get(node)?.abort();
    reads.delete(node);
  }
  function history(kind, id = null, page = 1, restore = null) {
    const order = target;
    const node = kind === 'invoices' ? invoices : payments;
    if (!order || !node) return;
    cancelRead(node);
    const controller = new AbortController();
    const context = getContext();
    const intent = invoiceIntent;
    reads.set(node, controller);
    const current = () => target === order && context === getContext() && reads.get(node) === controller
      && (kind === 'invoices' || selected?.invoiceId === id);
    const endpoint = `/api/sales-orders/${order.orderId}/invoices` + (kind === 'payments' ? `/${id}/payments` : '');
    const title = kind === 'invoices' ? 'Invoices for this order' : 'Payment history';
    const subhead = heading(title, 'h4', button('Refresh ' + kind, () => history(kind, id), 'button ghost finance-secondary-button'));
    node.replaceChildren(subhead, el('p', 'Loading from ERP…', 'finance-inline-note muted'));
    void (async () => {
      try {
        const pageSize = 20;
        const data = await request(pagedPath(endpoint, page, pageSize), { signal: controller.signal, context });
        if (!current()) return;
        const result = decodePage(data, page, pageSize, kind === 'invoices' ? 'invoiceId' : 'paymentId');
        const list = el('ul', '', kind === 'invoices' ? 'finance-record-list' : 'finance-payment-list');
        for (const row of result.items) {
          if (kind === 'invoices') {
            if (!validId(row.invoiceId) || row.orderId !== order.orderId || typeof row.invoiceNo !== 'string'
              || row.currencyCode !== order.currencyCode || !Number.isFinite(row.totalAmount))
              throw new Error('The returned invoice could not be verified.');
            const buttonRow = button('', () => {
              if (target !== order) return;
              lookup.value = String(row.invoiceId);
              void load(row.invoiceId);
            }, 'finance-record');
            buttonRow.dataset.invoiceId = String(row.invoiceId);
            buttonRow.setAttribute('aria-pressed', String(selected?.invoiceId === row.invoiceId));
            const identity = el('span', '', 'finance-record-identity');
            identity.append(el('strong', row.invoiceNo), el('span', `ID #${row.invoiceId}`, 'finance-record-meta muted'));
            const amount = el('span', '', 'finance-record-aside');
            amount.append(el('span', money(row.totalAmount, row.currencyCode), 'finance-amount'));
            const chevron = el('span', '›', 'finance-record-chevron');
            chevron.setAttribute('aria-hidden', 'true');
            amount.append(chevron);
            buttonRow.append(identity, amount);
            const li = el('li'); li.append(buttonRow); list.append(li);
          } else {
            if (!validId(row.paymentId) || row.invoiceId !== id || typeof row.paymentNo !== 'string'
              || row.currencyCode !== selected.currencyCode || !Number.isFinite(row.amount))
              throw new Error('The returned payment could not be verified.');
            const item = el('li', '', 'finance-payment-row');
            const identity = el('span', '', 'finance-record-identity');
            const ref = el('span', '', 'finance-payment-reference');
            ref.append(el('strong', row.paymentNo));
            const type = paymentLabel(row);
            if (type) ref.append(el('span', type, 'badge status-draft'));
            identity.append(ref, el('span', `ID #${row.paymentId}`, 'finance-record-meta muted'));
            const time = el('time', displayDate(row.paidOn), 'finance-payment-date muted');
            time.dateTime = row.paidOn;
            item.append(identity, time, el('span', money(row.amount, row.currencyCode), 'finance-amount'));
            list.append(item);
          }
        }
        const empty = kind === 'invoices' ? 'No invoices for this order yet.' : 'No payments recorded for this invoice.';
        node.replaceChildren(subhead, result.items.length ? list : el('p', empty, 'finance-inline-note muted'));
        const paging = el('div', '', 'finance-history-controls');
        if (page > 1) paging.append(button('Previous ' + kind, () => history(kind, id, page - 1), 'button ghost finance-secondary-button'));
        if (result.nextPage) paging.append(button('Next ' + kind, () => history(kind, id, result.nextPage), 'button ghost finance-secondary-button'));
        if (paging.childElementCount) paging.prepend(el('span', `Page ${page}`, 'finance-record-meta muted'));
        if (paging.childElementCount) node.append(paging);
        if (kind === 'invoices') invoicePage = page;
        if (restore && restore.isCurrent() && invoiceIntent === intent) {
          if (result.items.some(row => row.invoiceId === restore.invoiceId)) {
            lookup.value = String(restore.invoiceId);
            await load(restore.invoiceId, null, restore.receipt);
          } else {
            feedback.textContent = 'The previously selected invoice is not in this refreshed list. Select an invoice to see its current balance.';
          }
        }
      } catch (error) {
        if (!current() || error.name === 'AbortError') return;
        if (error.status === 401) return onExpired();
        node.replaceChildren(subhead,
          el('p', 'History could not be loaded from this ERP. Check your connection and try again.', 'finance-inline-note muted'));
        if (restore && restore.isCurrent() && invoiceIntent === intent)
          feedback.textContent = 'The selected invoice could not be verified. Its previous balance is not shown.';
      }
    })();
  }

  function detach() {
    invoiceIntent++;
    invoicePage = 1;
    active?.abort();
    for (const node of reads.keys()) cancelRead(node);
    invoices = payments = null;
    active = target = selected = selectedContext = null;
    panel = output = feedback = lookup = issue = pay = null;
  }
  function syncButtons() {
    const allowed = canWrite();
    if (issue) issue.disabled = !allowed;
    if (pay) pay.disabled = !allowed || selected?.status !== 'ISSUED' || selectedContext !== getContext()
      || (invoiceBalance(selected)?.balanceDue ?? 1) <= 0;
  }
  function receiptCard(receipt) {
    const currency = receipt.payment.currencyCode;
    const box = el('aside', '', 'finance-receipt');
    const reference = el('div', '', 'finance-receipt-reference');
    reference.append(el('strong', receipt.payment.paymentNo), el('span', `ID #${receipt.payment.paymentId}`, 'muted'));
    const row = el('div', '', 'finance-receipt-row');
    row.append(reference, el('span', money(receipt.payment.amount, currency), 'finance-amount'));
    const amounts = el('dl', '', 'finance-receipt-values');
    amounts.append(group('Paid after this payment', money(receipt.paidAmount, currency)),
      group('Balance after this payment', money(receipt.balanceDue, currency)));
    box.append(el('h4', 'Payment verified in the ERP'), row, amounts,
      el('p', 'These amounts reflect the transaction time, not later activity.', 'finance-inline-note muted'));
    return box;
  }
  function recoveredPaymentCard(payment) {
    const box = el('aside', '', 'finance-receipt');
    const reference = el('div', '', 'finance-receipt-reference');
    reference.append(el('strong', payment.paymentNo), el('span', `ID #${payment.paymentId}`, 'muted'));
    const row = el('div', '', 'finance-receipt-row');
    row.append(reference, el('span', money(payment.amount, payment.currencyCode), 'finance-amount'));
    box.append(el('h4', 'Payment verified in the ERP'), row,
      el('p', 'Recovered from the ERP payment record. No payment was sent again. The invoice shows its current balance.',
        'finance-inline-note muted'));
    return box;
  }

  function show(invoice, receipt = null, context = null) {
    cancelRead(payments);
    payments = null;
    selected = invoice;
    selectedContext = context;
    output.replaceChildren();
    for (const row of invoices.querySelectorAll('[data-invoice-id]'))
      row.setAttribute('aria-pressed', String(row.dataset.invoiceId === String(invoice?.invoiceId)));
    if (receipt) output.append(receiptCard(receipt));
    if (!invoice) return;
    const info = el('section', '', 'finance-invoice');
    info.setAttribute('aria-label', 'Invoice details');
    const header = el('div', '', 'finance-invoice-header');
    const identity = el('div', '', 'finance-invoice-identity');
    identity.append(el('p', 'Invoice details', 'finance-kicker'),
      el('h4', invoice.invoiceNo),
      el('p', `Invoice ID #${invoice.invoiceId}`, 'muted finance-record-meta'));
    header.append(identity, invoiceBadge(invoice.status));
    const dates = el('dl', '', 'finance-invoice-dates');
    dates.append(group('Issued on', displayDate(invoice.issuedOn)), group('Due on', displayDate(invoice.dueOn)));
    info.append(header, dates);
    const balance = invoiceBalance(invoice);
    const totals = el('dl', '', 'finance-kpis');
    const credit = Boolean(balance && balance.balanceDue < 0);
    totals.append(
      group(credit ? 'Credit balance' : 'Outstanding balance', balance ? money(Math.abs(balance.balanceDue), invoice.currencyCode) : 'Unavailable', 'finance-kpi finance-kpi-focus'),
      group('Invoice total', money(invoice.totalAmount, invoice.currencyCode), 'finance-kpi'),
      group('Payments recorded', balance ? money(balance.paidAmount, invoice.currencyCode) : 'Unavailable', 'finance-kpi'));
    const breakdown = el('dl', '', 'finance-tax');
    breakdown.append(group('Subtotal before VAT', money(invoice.subtotalAmount, invoice.currencyCode)), group('VAT', money(invoice.taxAmount, invoice.currencyCode)));
    info.append(totals, breakdown);
    if (!balance) info.append(el('p', 'The connected ERP does not provide the current balance. The ERP still checks payments before saving.', 'finance-inline-note muted'));
    pay = null;
    if (invoice.status === 'ISSUED') {
      const order = target;
      pay = button('Record payment', () => {
        if (target === order && selected === invoice && selectedContext && selectedContext === getContext())
          openWrite('payment', order, invoice);
      }, 'button primary');
      const action = el('div', '', 'finance-payment-action');
      action.append(pay);
      if (balance?.balanceDue === 0) action.append(el('p', 'Nothing is due on this invoice.', 'finance-inline-note muted'));
      else if (credit) action.append(el('p', 'This invoice has a credit balance.', 'finance-inline-note muted'));
      info.append(action);
    }
    output.append(info);
    const lines = el('section', '', 'finance-section');
    const list = el('ul', '', 'finance-invoice-lines');
    for (const line of invoice.lines) {
      const item = el('li');
      const description = el('strong', `Line #${line.orderLineId} · Item #${line.itemId}`);
      const values = el('dl', '', 'finance-line-values');
      values.append(group('Quantity', displayNumber(line.quantity)),
        group('Unit price', money(line.unitPrice, invoice.currencyCode)),
        group('VAT ' + displayNumber(line.taxRate) + '%', money(line.taxAmount, invoice.currencyCode)));
      item.append(description, values);
      list.append(item);
    }
    lines.append(heading('Invoiced line items', 'h4'), list);
    output.append(lines);
    payments = el('section', '', 'finance-section');
    output.append(payments);
    history('payments', invoice.invoiceId);
    syncButtons();
  }
  async function load(invoiceId, receipt = null, recovery = null) {
    invoiceIntent++;
    const order = target;
    if (!order || (recovery && (!getContext() || recovery.orderId !== order.orderId || recovery.context !== getContext()))) return;
    active?.abort();
    const attempt = new AbortController();
    active = attempt;
    cancelRead(payments);
    payments = null;
    selected = selectedContext = null;
    pay = null;
    output.replaceChildren();
    if (receipt) output.append(receiptCard(receipt));
    feedback.textContent = 'Loading invoice from the ERP…';
    try {
      const context = getContext();
      const path = invoicePath(order.orderId, invoiceId);
      const options = { signal: attempt.signal, context };
      const current = () => context === getContext() && attempt === active && target === order;
      const data = await request(path, options);
      if (!current()) return;
      if (!validInvoice(data, order.orderId, invoiceId) || data.currencyCode !== order.currencyCode)
        throw new Error('The invoice could not be verified for the selected order.');
      if (receipt && receipt.payment.currencyCode !== data.currencyCode) throw new Error('The payment and invoice currencies did not match.');
      feedback.textContent = '';
      // The invoice and payment list are independent of an optional per-payment receipt read.
      show(data, receipt, context);
      if (!recovery) return;

      const receiptStatus = el('div', '', 'finance-recovery-status');
      receiptStatus.setAttribute('role', 'status');
      receiptStatus.append(el('p', 'Checking the saved payment receipt…', 'finance-inline-note muted'));
      output.prepend(receiptStatus);
      const receiptCurrent = () => current() && selected === data && selectedContext === context;
      try {
        const payment = await request(path + '/payments/' + recovery.paymentId, options);
        if (!receiptCurrent()) return;
        if (payment?.paymentId !== recovery.paymentId || payment.invoiceId !== invoiceId
          || typeof payment.paymentNo !== 'string' || !payment.paymentNo.trim()
          || !Number.isFinite(payment.amount) || payment.amount <= 0 || payment.currencyCode !== data.currencyCode)
          throw new Error('Unverified receipt');
        receiptStatus.replaceChildren(recoveredPaymentCard(payment));
      } catch (error) {
        if (!receiptCurrent() || error.name === 'AbortError') return;
        if (error.status === 401) return onExpired();
        receiptStatus.replaceChildren(el('p',
          'The saved payment receipt could not be refreshed. Check the payment history before recording another payment.',
          'finance-inline-note muted'));
      }
    } catch (error) {
      if (attempt !== active || target !== order || error.name === 'AbortError') return;
      if (error.status === 401) return onExpired();
      feedback.textContent = error.code === 'write_context_changed' ? 'The ERP connection changed. Sign in again before continuing.'
        : error.status === 404 ? 'No invoice with this ID was found on this order.' : error.message;
    } finally {
      if (attempt === active) active = null;
    }
  }
  async function verifyOrderAndIssue(order) {
    const context = getContext();
    if (target !== order || !context || !canWrite()) return;
    active?.abort();
    const attempt = new AbortController();
    active = attempt;
    feedback.textContent = 'Verifying the order in the ERP…';
    try {
      const latest = await request(`/api/sales-orders/${order.orderId}`, { signal: attempt.signal, context });
      if (attempt !== active || target !== order || context !== getContext()) return;
      if (latest?.orderId !== order.orderId || latest.orderNo !== order.orderNo || latest.customerId !== order.customerId
          || latest.currencyCode !== order.currencyCode || latest.orderedOn !== order.orderedOn
          || latest.status !== 'CONFIRMED' || !Array.isArray(latest.lines)
          || latest.lines.length !== order.lines.length || latest.lines.some(item => !order.lines.some(original =>
            original.orderLineId === item.orderLineId && original.itemId === item.itemId && original.quantity === item.quantity))) {
        throw new Error('The ERP order did not match the selected record. Refresh the list and verify it again.');
      }
      feedback.textContent = '';
      openWrite('invoice', latest);
    } catch (error) {
      if (attempt !== active || target !== order || error.name === 'AbortError') return;
      if (error.status === 401) return onExpired();
      feedback.textContent = error.code === 'write_context_changed' ? 'The ERP connection changed. Sign in again before continuing.' : error.message;
    } finally {
      if (attempt === active) active = null;
    }
  }
  function attach(order, restore = null) {
    detach();
    target = order;
    panel = el('section', '', 'finance-panel');
    panel.setAttribute('aria-label', 'Invoice and payment');
    if (order.status === 'CONFIRMED' && order.lines.some(line => lineProgress(line)?.canInvoice !== false)) {
      issue = button('Invoice shipped items', () => void verifyOrderAndIssue(order), 'button primary');
    }
    panel.append(heading('Invoice and payment', 'h3', issue),
      el('p', 'Records are updated in the ERP only. This preview does not transfer funds.', 'finance-inline-note muted'));
    const form = el('form', '', 'finance-lookup');
    form.method = 'post';
    const label = el('label', 'Invoice ID');
    lookup = document.createElement('input');
    lookup.required = true;
    lookup.type = 'number';
    lookup.min = '1';
    lookup.max = '2147483647';
    lookup.step = '1';
    label.append(lookup);
    const view = el('button', 'Load invoice', 'button ghost');
    view.type = 'submit';
    form.append(label, view);
    form.addEventListener('submit', event => {
      event.preventDefault();
      if (target !== order) return;
      try { void load(idFrom(lookup.value)); }
      catch (error) { feedback.textContent = error.message; }
    });
    feedback = el('p', '', 'notice finance-feedback');
    feedback.setAttribute('role', 'status');
    output = el('div', '', 'finance-output');
    invoices = el('section', '', 'finance-section finance-invoice-list');
    const fallback = el('details', '', 'finance-fallback');
    fallback.append(el('summary', 'Find invoice by ID'), form);
    panel.append(invoices, fallback, feedback, output);
    history('invoices', null, restore?.page ?? 1, restore);
    syncButtons();
    return panel;
  }
  async function applyResult(orderId, type, data) {
    if (target?.orderId !== orderId || !lookup) return;
    if (type === 'invoice' && validInvoice(data, orderId)) {
      history('invoices');
      active?.abort();
      active = null;
      lookup.value = String(data.invoiceId);
      feedback.textContent = '';
      show(data, null, getContext());
    }
    if (type === 'payment' && validReceipt(data, data?.payment?.invoiceId)) {
      lookup.value = String(data.payment.invoiceId);
      await load(data.payment.invoiceId, data);
    }
  }
  async function recoverPayment(saved) {
    if (!target || target.orderId !== saved.orderId || !lookup || saved.context !== getContext()) return;
    lookup.value = String(saved.invoiceId);
    await load(saved.invoiceId, null, saved);
  }
  function invoiceSelection() {
    return target && selected && selectedContext && selectedContext === getContext()
      ? { orderId: target.orderId, invoiceId: selected.invoiceId, context: selectedContext, page: invoicePage }
      : null;
  }
  return { attach, detach, syncButtons, applyResult, recoverPayment, invoiceSelection };
}
