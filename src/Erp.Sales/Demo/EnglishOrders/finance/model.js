const maxId = 2_147_483_647;
export const validId = value => Number.isInteger(value) && value >= 1 && value <= maxId;
export function idFrom(text) {
  const value = /^[1-9]\d{0,9}$/.test(text) ? Number(text) : NaN;
  if (!validId(value)) throw new Error('Enter a valid invoice ID.');
  return value;
}
const orderBase = orderId => {
  if (!validId(orderId)) throw new Error('Select a valid order.');
  return `/api/sales-orders/${orderId}/invoices`;
};
export function invoicePath(orderId, invoiceId) {
  if (!validId(invoiceId)) throw new Error('Enter a valid invoice ID.');
  return `${orderBase(orderId)}/${invoiceId}`;
}
const ref = (value, max, label) => {
  if (!value || value.length > max) throw new Error(`Enter a valid ${label}.`);
  return value;
};
function positiveDecimal(value, places, integerDigits, label) {
  const normalized = value.replace(',', '.');
  if (!new RegExp(`^(?:0|[1-9]\\d{0,${integerDigits - 1}})(?:\\.\\d{1,${places}})?$`).test(normalized)
      || !/[1-9]/.test(normalized)) throw new Error(`Enter a valid ${label}.`);
  return Number(normalized);
}
function date(value, label) {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value) || value.startsWith('0000-')) throw new Error(`Enter a valid ${label}.`);
  const parsed = new Date(value + 'T00:00:00Z');
  if (!Number.isFinite(+parsed) || parsed.toISOString().slice(0,10) !== value) throw new Error(`Enter a valid ${label}.`);
  return value;
}
export function invoiceCommand(order, get, today) {
  const issuedOn = date(get('issuedOn'), 'invoice date');
  const dueOn = date(get('dueOn'), 'due date');
  if (issuedOn < order.orderedOn || issuedOn > today || dueOn < issuedOn) throw new Error('Check the invoice and due dates.');
  const lines = [];
  let displayLimit = 0;
  const seen = new Set();
  for (const line of order.lines) {
    const value = get('billed-' + line.orderLineId);
    if (!value) continue;
    if (!validId(line.orderLineId) || seen.has(line.orderLineId)) throw new Error('The order line could not be verified.');
    seen.add(line.orderLineId);
    const quantity = positiveDecimal(value, 3, 9, 'invoice quantity');
    const progress = lineProgress(line);
    if (progress && issuedOn === progress.invoiceAsOfDate && (!progress.canInvoice || quantity > progress.availableToInvoiceQuantity))
      throw new Error('The invoice quantity exceeds the quantity currently available to invoice.');
    if (quantity > line.quantity) throw new Error('The invoice quantity cannot exceed the ordered quantity.');
    if (!money(line.unitPrice) || line.unitPrice < 0 || !Number.isFinite(line.taxRate) || line.taxRate < 0 || line.taxRate > 100)
      throw new Error('The ERP line price or VAT could not be verified.');
    // This is a conservative display-safety bound, not an authoritative invoice preview.
    displayLimit += quantity * line.unitPrice * (1 + line.taxRate / 100) + 0.02;
    if (!money(displayLimit)) throw new Error('This amount exceeds the safe display limit of the local preview.');
    lines.push({ orderLineId: line.orderLineId, quantity });
  }
  if (!lines.length || lines.length > 100) throw new Error('Enter quantities for 1–100 distinct invoice lines.');
  return { path: orderBase(order.orderId), body: {
    invoiceNo: ref(get('invoiceNo'), 24, 'invoice number'), issuedOn, dueOn, lines,
  } };
}
export function paymentCommand(order, invoice, get, today) {
  const paidOn = date(get('paidOn'), 'payment date');
  if (invoice.orderId !== order.orderId || invoice.status !== 'ISSUED') throw new Error('Select an invoice that can accept a payment.');
  if (paidOn < invoice.issuedOn || paidOn > today) throw new Error('The payment date must be between the invoice date and today.');
  // Limiting the preview to ten digits keeps cent values exact for ordinary JS display/comparison.
  const amount = positiveDecimal(get('amount'), 2, 10, 'payment amount');
  if (amount > invoice.totalAmount) throw new Error('The payment amount cannot exceed the invoice total.');
  return { path: invoicePath(order.orderId, invoice.invoiceId) + '/payments', body: {
    paymentNo: ref(get('paymentNo'), 32, 'payment reference'), paidOn, amount,
  } };
}
const money = value => typeof value === 'number' && Number.isFinite(value) && Math.abs(value) < 1e10;
const currency = value => typeof value === 'string' && /^[A-Z]{3}$/.test(value);
// The outstanding amount is authoritative; never infer it from fallback data.
export function invoiceBalance(value) {
  return money(value?.paidAmount) && value.paidAmount >= 0 && money(value.balanceDue)
    ? { paidAmount: value.paidAmount, balanceDue: value.balanceDue } : null;
}
export function validInvoice(value, orderId, invoiceId = value?.invoiceId) {
  return validId(invoiceId) && value?.invoiceId === invoiceId && value.orderId === orderId
    && typeof value.invoiceNo === 'string' && value.invoiceNo.length > 0
    && currency(value.currencyCode) && ['ISSUED','CANCELLED'].includes(value.status)
    && [value.subtotalAmount,value.taxAmount,value.totalAmount].every(x => money(x) && x >= 0)
    && [value.issuedOn,value.dueOn].every(x => typeof x === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(x))
    && Array.isArray(value.lines) && value.lines.every(x => x && validId(x.lineNo) && validId(x.orderLineId) && validId(x.itemId)
      && Number.isFinite(x.quantity) && x.quantity > 0
      && [x.unitPrice,x.taxRate,x.subtotalAmount,x.taxAmount].every(y => money(y) && y >= 0));
}
export function validReceipt(value, invoiceId) {
  const paid = value?.payment;
  return validId(invoiceId) && paid?.invoiceId === invoiceId && validId(paid.paymentId) && paid.reversesPaymentId == null
    && typeof paid.paymentNo === 'string' && paid.paymentNo.length > 0 && currency(paid.currencyCode)
    && typeof paid.paidOn === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(paid.paidOn)
    && [paid.amount,value.invoiceTotal,value.paidAmount,value.balanceDue].every(money) && paid.amount > 0;
}
export function lineProgress(line) {
  const p = line?.progress;
  const keys = ['orderedQuantity', 'shippedQuantity', 'remainingToShipQuantity', 'availableToInvoiceQuantity'];
  return p && keys.every(k => typeof p[k] === 'number' && Number.isFinite(p[k]) && p[k] >= 0)
    && typeof p.canShip === 'boolean' && typeof p.canInvoice === 'boolean' ? p : null;
}
export function matchesFinanceWrite(sent, value) {
  if (!['invoice', 'payment', 'ship'].includes(sent.type)) return true;
  try {
    const body = JSON.parse(sent.body);
    if (sent.type === 'ship') return validId(value?.shipmentId) && validId(value?.movementId)
      && value.orderLineId === body.orderLineId && value.locationId === body.locationId && value.quantity === body.quantity;
    if (sent.type === 'invoice') return validInvoice(value, sent.orderId) && value.invoiceNo === body.invoiceNo
      && value.issuedOn === body.issuedOn && value.dueOn === body.dueOn
      && value.lines.length === body.lines.length && body.lines.every(line => value.lines.some(
        found => found.orderLineId === line.orderLineId && found.quantity === line.quantity));
    const match = /^\/api\/sales-orders\/([1-9]\d*)\/invoices\/([1-9]\d*)\/payments$/.exec(sent.path);
    return Number(match?.[1]) === sent.orderId && validReceipt(value, Number(match?.[2]))
      && value.payment.paymentNo === body.paymentNo && value.payment.amount === body.amount && value.payment.paidOn === body.paidOn;
  } catch { return false; }
}
