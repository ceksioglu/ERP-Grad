import type { components } from '@/shared/api/generated/schema';
import type { Formatters } from '@/shared/format';
import type { BadgeTone } from '@/shared/ui';

export type OrderSummary = components['schemas']['OrderHeader'];
export type Order = components['schemas']['OrderDetail'];
export type OrderLine = components['schemas']['OrderLineView'];
export type NewOrderRequest = components['schemas']['NewOrder'];
export type OrderLineRequest = components['schemas']['OrderLineInput'];
export type Item = components['schemas']['ItemDetails'];
export type Customer = components['schemas']['CustomerDetails'];

/** The API takes any three-letter code; these are the ones offered. Items' list prices are in the first. */
export const currencies = ['TRY', 'EUR', 'USD', 'GBP'] as const;
export const listPriceCurrency = currencies[0];

/** The standard VAT rate, which a new line starts with. */
const standardTaxRate = 20;

/** Drafts are still being worked on; confirmed orders are planned, shipped and invoiced. */
export function statusTone(status: string): BadgeTone {
  return status === 'CONFIRMED' ? 'success' : status === 'DRAFT' ? 'info' : 'neutral';
}

/** Today in the browser's time zone, as the API wants it: YYYY-MM-DD. */
export function today(now = new Date()): string {
  const two = (value: number) => String(value).padStart(2, '0');
  return `${now.getFullYear()}-${two(now.getMonth() + 1)}-${two(now.getDate())}`;
}

/** The new order form's values: strings, as typed. */
export interface OrderValues {
  orderNo: string;
  customerId: string;
  orderedOn: string;
  currencyCode: string;
}

/** A new order's, dated today; or from the request a pending save is waiting to send again. */
export function orderValues(source: NewOrderRequest | undefined): OrderValues {
  return {
    orderNo: source?.orderNo ?? '',
    customerId: source ? String(source.customerId) : '',
    orderedOn: source?.orderedOn ?? today(),
    currencyCode: source?.currencyCode ?? currencies[0],
  };
}

/**
 * The highest of these order numbers, so the next one can follow it: people choose the numbers, and the newest order
 * doesn't always have the highest. Digits compare as numbers, so 10 comes after 9.
 */
export function highestNumber(orders: readonly OrderSummary[]): string | undefined {
  const numbers = orders.map((order) => order.orderNo);
  return numbers.sort((a, b) => a.localeCompare(b, 'en', { numeric: true })).at(-1);
}

/** The line form's values: strings, as typed. */
export interface LineValues {
  itemId: string;
  quantity: string;
  unitPrice: string;
  taxRate: string;
}

/** From a saved line or a pending save's request; a new line has only the standard tax rate. */
export function lineValues(source: OrderLineRequest | undefined, format: Formatters): LineValues {
  return {
    itemId: source ? String(source.itemId) : '',
    quantity: format.numberInput(source?.quantity),
    unitPrice: format.numberInput(source?.unitPrice),
    taxRate: format.numberInput(source?.taxRate ?? standardTaxRate),
  };
}

export const itemLabel = (item: Item) => `${item.itemCode} – ${item.itemName}`;
