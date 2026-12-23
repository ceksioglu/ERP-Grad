import type { components } from '@/shared/api/generated/schema';
import { parseDecimal, type Formatters } from '@/shared/format';
import type { BadgeTone } from '@/shared/ui';

export type OrderSummary = components['schemas']['ProductionOrderSummary'];
export type Order = components['schemas']['ProductionOrderDetails'];
export type OrderComponent = components['schemas']['OrderComponentDetails'];
export type OrderOperation = components['schemas']['OrderOperationDetails'];
export type NewOrderRequest = components['schemas']['NewOrderRequest'];
export type MaterialRequest = components['schemas']['MaterialRequest'];
export type ReceiptRequest = components['schemas']['ReceiptRequest'];
export type ResponsibleRequest = components['schemas']['ResponsibleRequest'];
export type ReceiptRow = components['schemas']['ProductionReceiptRow'];
export type ItemUnit = components['schemas']['ItemUnitDetails'];
export type Location = components['schemas']['LocationDetails'];
export type Employee = components['schemas']['EmployeeView'];

export const orderStatuses = ['PLANNED', 'RELEASED', 'IN_PROGRESS', 'COMPLETED', 'CANCELLED'] as const;
export type OrderStatus = (typeof orderStatuses)[number];

/** Planned and released orders wait; one in progress is being made; completed ones are done. */
export function statusTone(status: string): BadgeTone {
  switch (status) {
    case 'IN_PROGRESS':
      return 'warning';
    case 'COMPLETED':
      return 'success';
    case 'CANCELLED':
      return 'neutral';
    default:
      return 'info';
  }
}

export function operationTone(status: string): BadgeTone {
  return status === 'COMPLETED' ? 'success' : status === 'IN_PROGRESS' ? 'warning' : 'neutral';
}

/**
 * What each status allows (MFG-13 to MFG-21), so the screen only offers what the API would take. The API still checks
 * every request: these only hide buttons.
 */
export function allows(order: Order) {
  const open = order.status === 'RELEASED' || order.status === 'IN_PROGRESS';
  return {
    release: order.status === 'PLANNED',
    start: order.status === 'RELEASED',
    complete: order.status === 'IN_PROGRESS' && order.receivedQuantity > 0,
    cancel: (order.status === 'PLANNED' || open) && order.receivedQuantity === 0,
    handOver: order.status === 'PLANNED' || open,
    issue: open,
    // A completed order gives back only what it didn't use: it made fewer than planned (MFG-18).
    return: open || (order.status === 'COMPLETED' && order.receivedQuantity < order.plannedQuantity),
    // Late receipts are fine: a completed order that made fewer than planned still takes them (MFG-16), until its plan
    // is closed and has given back what wasn't made.
    receive:
      (order.status === 'IN_PROGRESS' || order.status === 'COMPLETED') &&
      order.receivedQuantity < order.plannedQuantity &&
      order.planStatus !== 'CLOSED',
    operations: order.status === 'IN_PROGRESS',
  };
}

/** Which of an order's operations can start or complete now: each waits for the one before it (MFG-11). */
export function operationActions(operations: readonly OrderOperation[]) {
  const sorted = [...operations].sort((a, b) => a.operationNo - b.operationNo);
  const canStart = new Set<number>();
  const canComplete = new Set<number>();
  sorted.forEach((operation, index) => {
    const previous = sorted[index - 1];
    if (operation.status === 'WAITING' && (!previous || previous.status !== 'WAITING')) {
      canStart.add(operation.orderOperationId);
    }
    if (operation.status === 'IN_PROGRESS' && (!previous || previous.status === 'COMPLETED')) {
      canComplete.add(operation.orderOperationId);
    }
  });
  return { canStart, canComplete };
}

/** The new order form's values: strings, as typed. An empty responsible employee means the signed-in one. */
export interface NewOrderValues {
  planId: string;
  planLineId: string;
  quantity: string;
  start: string;
  finish: string;
  responsibleId: string;
}

export function newOrderValues(
  source: Partial<NewOrderRequest> | undefined,
  planId: string,
  format: Formatters,
): NewOrderValues {
  return {
    planId,
    planLineId: source?.productionPlanLineId ? String(source.productionPlanLineId) : '',
    quantity: format.numberInput(source?.plannedQuantity),
    start: source?.plannedStartDate ?? '',
    finish: source?.plannedFinishDate ?? '',
    responsibleId: source?.responsibleEmployeeId ? String(source.responsibleEmployeeId) : '',
  };
}

/** A material issue or return. An empty date means today. */
export interface MaterialValues {
  componentId: string;
  locationId: string;
  quantity: string;
  date: string;
}

export function materialValues(source: Partial<MaterialRequest> | undefined, format: Formatters): MaterialValues {
  return {
    componentId: source?.componentItemId ? String(source.componentItemId) : '',
    locationId: source?.locationId ? String(source.locationId) : '',
    quantity: format.numberInput(source?.quantity),
    date: source?.date ?? '',
  };
}

/** A receipt of finished goods. Serial numbers are typed one after the other, split on commas, spaces or lines. */
export interface ReceiptValues {
  locationId: string;
  quantity: string;
  date: string;
  serialNumbers: string;
  notes: string;
}

export function receiptValues(source: Partial<ReceiptRequest> | undefined, format: Formatters): ReceiptValues {
  return {
    locationId: source?.locationId ? String(source.locationId) : '',
    quantity: format.numberInput(source?.quantity),
    date: source?.date ?? '',
    serialNumbers: (source?.serialNumbers ?? []).join(', '),
    notes: source?.notes ?? '',
  };
}

export function splitSerialNumbers(text: string): string[] {
  return text
    .split(/[\s,;]+/)
    .map((serial) => serial.trim())
    .filter((serial) => serial !== '');
}

/** A typed quantity: null when empty, NaN when it isn't a number. */
export const quantityOf = (text: string) => parseDecimal(text);

/** The part of an order's page that acted last: only its message stays, so one "Saved." shows at a time. */
export type OrderPart = 'status' | 'handOver' | 'materials' | 'operations' | 'receipts';

/**
 * Whether a part shows its save's message: the latest part's, and one still waiting for an answer, always. Before any
 * part has acted (a save left pending before a reload, then retried), every message shows.
 */
export function showsSave(status: string, part: OrderPart, latest: OrderPart | null): boolean {
  if (status === 'idle') return false;
  if (latest === null || part === latest) return true;
  return status === 'saving' || status === 'pending' || status === 'refreshFailed';
}

/** "Ayşe Yılmaz (E-0002)". */
export function employeeLabel(employee: Pick<Employee, 'firstName' | 'lastName' | 'employeeNo'>): string {
  return `${employee.firstName} ${employee.lastName} (${employee.employeeNo})`;
}
