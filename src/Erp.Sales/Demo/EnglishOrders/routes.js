export const maxId = 2_147_483_647;
const idPattern = '[1-9][0-9]{0,9}';
export const emptyKey = '00000000-0000-0000-0000-000000000000';
export function validKey(value) {
  return typeof value === 'string' && value !== emptyKey && /^[\da-f]{8}(?:-[\da-f]{4}){3}-[\da-f]{12}$/i.test(value);
}
export function salesRoute(method, path) {
  if (method === 'POST' && path === '/api/sales-orders') return 'create';
  if (method === 'POST') {
    for (const [suffix, type] of [['lines','add'],['confirmation','confirm']]) {
      if (new RegExp('^/api/sales-orders/' + idPattern + '/' + suffix + '$').test(path)) return type;
    }
  }
  if (method === 'POST') {
    const shipment = new RegExp('^/api/sales-orders/(' + idPattern + ')/shipment-documents(?:/(' + idPattern + ')/(completion|responsibility))?$').exec(path);
    if (shipment && Number(shipment[1]) <= maxId && (!shipment[2] || Number(shipment[2]) <= maxId))
      return shipment[3] === 'completion' ? 'complete-shipment'
        : shipment[3] === 'responsibility' ? 'reassign-shipment' : 'prepare-shipment';
  }
  if (method === 'POST') {
    const invoice = new RegExp('^/api/sales-orders/(' + idPattern + ')/invoices$').exec(path);
    if (invoice && Number(invoice[1]) <= maxId) return 'invoice';
    const payment = new RegExp('^/api/sales-orders/(' + idPattern + ')/invoices/(' + idPattern + ')/payments$').exec(path);
    if (payment && Number(payment[1]) <= maxId && Number(payment[2]) <= maxId) return 'payment';
  }
  if (new RegExp('^/api/sales-orders/' + idPattern + '/lines/' + idPattern + '$').test(path)) {
    if (method === 'PUT') return 'edit';
    if (method === 'DELETE') return 'remove';
  }
  return null;
}

export function financeHistoryRoute(method, path) {
  if (method !== 'GET') return false;
  const found = new RegExp('^/api/sales-orders/(' + idPattern + ')/invoices(?:/(' + idPattern + ')/payments)?$').exec(path);
  return Boolean(found && Number(found[1]) <= maxId && (!found[2] || Number(found[2]) <= maxId));
}

export function invoiceDetailRoute(method, path) {
  if (method !== 'GET') return false;
  const match = new RegExp('^/api/sales-orders/(' + idPattern + ')/invoices/(' + idPattern + ')$').exec(path);
  return Boolean(match && Number(match[1]) <= maxId && Number(match[2]) <= maxId);
}

export function paymentDetailRoute(method, path) {
  if (method !== 'GET') return false;
  const match = new RegExp('^/api/sales-orders/(' + idPattern + ')/invoices/(' + idPattern + ')/payments/(' + idPattern + ')$').exec(path);
  return Boolean(match && match.slice(1).every(id => Number(id) <= maxId));
}


export function shipmentDocumentReadRoute(method, path) {
  if (method !== 'GET') return false;
  const match = new RegExp('^/api/sales-orders/(' + idPattern + ')/shipment-documents/(' + idPattern + ')$').exec(path);
  return Boolean(match && match.slice(1).every(id => Number(id) <= maxId));
}

export function employeeLookupRoute(method, url) {
  if (method !== 'GET' || url.pathname !== '/api/employees') return false;
  const q = url.searchParams;
  return q.getAll('pageSize').length === 1 && q.get('pageSize') === '12'
    && q.getAll('search').length <= 1 && (q.get('search')?.length ?? 0) <= 60
    && [...q.keys()].every(key => key === 'pageSize' || key === 'search');
}
