import type { components } from '@/shared/api/generated/schema';
import type { Formatters } from '@/shared/format';

export type CountRequest = components['schemas']['StockCountRequest'];
export type CountResult = components['schemas']['StockCountResult'];

/** The count form's values, as typed. */
export interface CountValues {
  locationId: string;
  itemId: string;
  counted: string;
  countedOn: string;
  reason: string;
}

/** The form's values from a request (a pending save's, or the location and item in the address). */
export function countValues(source: Partial<CountRequest>, format: Formatters): CountValues {
  return {
    locationId: source.locationId ? String(source.locationId) : '',
    itemId: source.itemId ? String(source.itemId) : '',
    counted: format.numberInput(source.countedQuantity),
    countedOn: source.countedOn ?? '',
    reason: source.reason ?? '',
  };
}

/** Counted minus recorded, to the 3 decimals quantities keep: what a count posts, positive for a surplus. */
export function countDifference(counted: number, recorded: number): number {
  return Math.round((counted - recorded) * 1000) / 1000;
}

/** "+2 Piece", "−2 Piece" or "0 Piece". */
export function signedDifference(difference: number, unit: string | undefined, format: Formatters): string {
  const sign = difference > 0 ? '+' : difference < 0 ? '−' : '';
  return `${sign}${format.quantity(Math.abs(difference), unit)}`;
}
