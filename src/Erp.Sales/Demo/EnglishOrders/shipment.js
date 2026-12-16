import { maxId, validKey } from './routes.js';

export const shipmentActions = ['prepare-shipment', 'complete-shipment', 'reassign-shipment'];
export const validShipmentId = value => Number.isInteger(value) && value > 0 && value <= maxId;
const quantityValid = n => Number.isFinite(n) && n > 0 && n <= 999999999.999;
export const shipmentPath = (orderId, documentId) =>
  `/api/sales-orders/${orderId}/shipment-documents` + (documentId === undefined ? '' : `/${documentId}`);
export function verifiedShipment(value, orderId, documentId) {
  if (!value || value.orderId !== orderId || !validShipmentId(value.documentId)
      || (documentId !== undefined && value.documentId !== documentId)
      || value.shipmentNumber !== `SHP-${String(value.documentId).padStart(8, '0')}`
      || ![value.orderLineId, value.locationId, value.createdBy, value.responsibleEmployeeId].every(validShipmentId)
      || !quantityValid(value.preparedQuantity)) return null;
  if (value.shipmentId === null) {
    if (value.actualQuantity !== null || value.completedBy !== null || value.completedOn !== null) return null;
  } else if (!validShipmentId(value.shipmentId) || !quantityValid(value.actualQuantity)
      || value.actualQuantity > value.preparedQuantity
      || value.completedBy !== value.responsibleEmployeeId || !/^\d{4}-\d{2}-\d{2}$/.test(value.completedOn ?? '')) return null;
  return value;
}

export function matchesShipmentWrite(sent, data) {
  if (!shipmentActions.includes(sent.type)) return true;
  const value = verifiedShipment(data, sent.orderId);
  try {
    const body = JSON.parse(sent.body);
    if (!value) return false;
    if (sent.type === 'prepare-shipment') {
      return sent.path === shipmentPath(value.orderId) && value.shipmentId === null
        && value.preparedQuantity === body.quantity && value.locationId === body.locationId
        && value.orderLineId === body.orderLineId && value.responsibleEmployeeId === body.responsibleEmployeeId
        && value.createdBy === sent.actorEmployeeId;
    }
    if (sent.type === 'reassign-shipment') {
      return sent.path === shipmentPath(value.orderId, value.documentId) + '/responsibility'
        && value.shipmentId === null && value.responsibleEmployeeId === body.responsibleEmployeeId;
    }
    return sent.path === shipmentPath(value.orderId, value.documentId) + '/completion'
      && validShipmentId(value.shipmentId) && value.actualQuantity === body.quantity && value.completedOn === body.shippedOn
      && value.completedBy === sent.actorEmployeeId;
  } catch { return false; }
}

export const canCompleteShipment = (document, employeeId) => Boolean(document && document.shipmentId === null
  && validShipmentId(employeeId) && document.responsibleEmployeeId === employeeId);
export const canReassignShipment = (document, employeeId, isAdmin) => Boolean(document && document.shipmentId === null
  && validShipmentId(employeeId) && (document.createdBy === employeeId || isAdmin));

const refKey = id => 'erp-o2c.shipment-document.v1.' + id;
export function rememberShipment(storage, accountId, context, orderId, documentId) {
  if (!validShipmentId(accountId) || !validKey(context) || !validShipmentId(orderId) || !validShipmentId(documentId)) return;
  try { storage?.setItem(refKey(accountId), JSON.stringify({ context, orderId, documentId })); } catch { /* session storage optional */ }
}
export function restoreShipment(storage, accountId, context, orderId) {
  if (!validShipmentId(accountId) || !validKey(context) || !validShipmentId(orderId)) return null;
  try {
    const saved = JSON.parse(storage?.getItem(refKey(accountId)) ?? 'null');
    return saved?.context === context && saved.orderId === orderId && validShipmentId(saved.documentId)
      ? saved.documentId : null;
  } catch { return null; }
}
