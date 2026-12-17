import { validId } from './finance/model.js';
import { validKey } from './routes.js';

const key = 'erp-o2c.confirmed-payment.v1';
function validRecord(row) {
  return validId(row?.userId) && validKey(row.context) && validId(row.orderId)
    && validId(row.invoiceId) && validId(row.paymentId);
}

export function rememberConfirmedPayment(storage, actor, context, orderId, invoiceId, paymentId) {
  const record = {userId: actor?.userId, context, orderId, invoiceId, paymentId};
  if (!validRecord(record)) return false;
  try {
    storage.setItem(key, JSON.stringify(record));
    return true;
  } catch { return false; }
}

export function restoreConfirmedPayment(storage, actor, context) {
  if (!validId(actor?.userId) || !validKey(context)) return null;
  try {
    const record = JSON.parse(storage.getItem(key));
    return validRecord(record) && record.userId === actor.userId && record.context === context ? record : null;
  } catch { return null; }
}
