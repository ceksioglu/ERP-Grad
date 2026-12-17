const statuses = {
  DRAFT: ['Draft', 'draft'],
  CONFIRMED: ['Confirmed', 'confirmed'],
  CANCELLED: ['Cancelled', 'cancelled'],
};
export function statusLabel(value) {
  return Object.hasOwn(statuses, value) ? statuses[value] : [String(value ?? 'Unknown'), 'unknown'];
}
export function displayDate(value) {
  if (typeof value !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(value)) return '—';
  const d = new Date(`${value}T00:00:00Z`);
  return Number.isNaN(d.getTime()) ? '—' : new Intl.DateTimeFormat('en-US', {
    day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC',
  }).format(d);
}
export function displayNumber(value) {
  return typeof value === 'number' && Number.isFinite(value)
    ? new Intl.NumberFormat('en-US', { maximumFractionDigits: 3 }).format(value) : '—';
}
export function displayMoney(value, currency) {
  if (typeof value !== 'number' || !Number.isFinite(value)) return '—';
  try {
    return new Intl.NumberFormat('en-US', { style: 'currency', currency, currencyDisplay: 'code', minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(value);
  } catch {
    return displayNumber(value);
  }
}
export const maxPage = 100000;
export const maxPageSize = 200;
function positiveInteger(value,max) {
  return Number.isInteger(value) && value >= 1 && value <= max;
}
export function pagedPath(path, page, pageSize) {
  if (!positiveInteger(page,maxPage) || !positiveInteger(pageSize,maxPageSize))
    throw new Error('invalid_page_request');
  return path + '?' + new URLSearchParams({page: String(page), pageSize: String(pageSize)});
}
export function pagePath(pageSize, page) {
  return pagedPath('/api/sales-orders', page, pageSize);
}
export function decodePage(data, page, pageSize, key = 'orderId') {
  if (!positiveInteger(page,maxPage) || !positiveInteger(pageSize,maxPageSize)
      || !data || data.page !== page || data.pageSize !== pageSize
      || !Number.isSafeInteger(data.total) || data.total < 0
      || !Array.isArray(data.items) || data.items.length > pageSize
      || data.items.some(row => !positiveInteger(row?.[key],2147483647))) {
    throw new Error('invalid_page');
  }
  return {items: data.items, total: data.total, nextPage: page < maxPage && page * pageSize < data.total ? page + 1 : null};
}
export function validPagingQuery(params) {
  const limits = {page: maxPage, pageSize: maxPageSize};
  if ([...params.keys()].some(key => !Object.hasOwn(limits,key))) return false;
  return Object.entries(limits).every(([key, maximum]) => {
    const values = params.getAll(key);
    return values.length <= 1 && values.every(value => /^[1-9]\d*$/.test(value) && Number(value) <= maximum);
  });
}

export function loginFailureMessage(code, fallback) {
  switch (code) {
    case 'invalid_credentials': return 'Invalid username or password.';
    case 'account_locked': return 'The account is locked. Try again later or contact your administrator.';
    case 'employee_not_active': return 'This account cannot sign in. Contact your administrator.';
    default: return fallback;
  }
}


const selectionKey = 'erp-o2c.selection.v1';
const safeOrderId = value => Number.isInteger(value) && value > 0 && value <= 2147483647;
export function accountIdentity(profile) {
  if (!safeOrderId(profile?.userId) || typeof profile.userName !== 'string' || !profile.userName.trim()) return null;
  return { userId: profile.userId, userName: profile.userName };
}
const sameAccount = (left, right) => left && right && left.userId === right.userId && left.userName === right.userName;
export function rememberOrder(storage, identity, orderId) {
  if (!accountIdentity(identity) || !safeOrderId(orderId)) return;
  try { storage.setItem(selectionKey, JSON.stringify({ ...accountIdentity(identity), orderId })); }
  catch { /* Selection is optional when tab storage is unavailable. */ }
}
export function restoreOrder(storage, identity) {
  if (!accountIdentity(identity)) return null;
  try {
    const saved = JSON.parse(storage.getItem(selectionKey));
    return sameAccount(saved, identity) && safeOrderId(saved.orderId) ? saved.orderId : null;
  } catch { return null; }
}
export function forgetOrder(storage, identity, orderId) {
  const saved = restoreOrder(storage, identity);
  if (saved === null || (orderId !== undefined && orderId !== saved)) return;
  try { storage.removeItem(selectionKey); } catch { /* Selection is optional. */ }
}

export function salesAccessNotice(status, canReconnect) {
  switch (status) {
    case 'checking':
      return { title: 'Checking ERP access', description: 'Sales buttons stay disabled until this account and the ERP connection are verified.' };
    case 'profile-unavailable':
      return { title: 'ERP account could not be verified', description: 'Sales buttons are disabled because the app could not confirm this account’s permissions. Viewing orders may still work.', retry: canReconnect };
    case 'read-only':
      return { title: 'View-only access', description: 'Only Sales and Admin accounts can create orders, ship items, issue invoices, or record payments.' };
    case 'connection-unavailable':
      return { title: 'ERP write connection unavailable', description: 'This account can make changes, but the app could not verify a connection to save them. You can still view available records.', retry: canReconnect };
    default: return null;
  }
}
