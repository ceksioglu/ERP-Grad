import type { components } from '@/shared/api/generated/schema';
import type { Formatters } from '@/shared/format';
import type { BadgeTone } from '@/shared/ui';

export type Balance = components['schemas']['StockBalanceRow'];
export type Movement = components['schemas']['MovementDetails'];
export type Item = components['schemas']['ItemDetails'];
export type Location = components['schemas']['LocationDetails'];

/** Every movement type the API posts (inventory.movement_type), for the filter. Rows show the API's own label. */
export const movementTypes = [
  'RECEIPT',
  'PURCHASE_RETURN',
  'SALE_ISSUE',
  'SALE_RETURN',
  'PROD_ISSUE',
  'PROD_RETURN',
  'PROD_RECEIPT',
  'TRANSFER_OUT',
  'TRANSFER_IN',
  'ADJUSTMENT_IN',
  'ADJUSTMENT_OUT',
  'REVERSAL_OUT',
  'REVERSAL_IN',
] as const;
export type MovementType = (typeof movementTypes)[number];

export function directionTone(direction: string): BadgeTone {
  return direction === 'IN' ? 'success' : 'warning';
}

/** "+5 Piece" for stock in, "−3 Piece" for stock out: the API sends quantities without a sign. */
export function signedQuantity(movement: Movement, format: Formatters): string {
  return `${movement.direction === 'IN' ? '+' : '−'}${format.quantity(movement.quantity, movement.unitLabel)}`;
}

/** A filter's id from the address, or nothing. */
export function idFilter(value: string): number | undefined {
  const id = Number(value);
  return Number.isInteger(id) && id > 0 ? id : undefined;
}

/** A day filter from the address (YYYY-MM-DD), or nothing. */
export function dayFilter(value: string): string | undefined {
  return /^\d{4}-\d{2}-\d{2}$/.test(value) ? value : undefined;
}

/** Whether a quantity has more than the 3 decimals quantities are stored with. */
export function tooPrecise(value: number): boolean {
  return Number(value.toFixed(3)) !== value;
}

/** "WH-01 – Main warehouse" or "OAK-BOARD – Oak board", for pickers. */
export function codeAndName(code: string, name: string): string {
  return `${code} – ${name}`;
}
