import type { components } from '@/shared/api/generated/schema';
import type { Formatters } from '@/shared/format';

export type Item = components['schemas']['ItemDetails'];
export type ItemRequest = components['schemas']['ItemRequest'];

/** What an item is for. CORE-1: at least one of them. */
export const itemRoles = ['isPurchasable', 'isManufacturable', 'isConsumable', 'isSellable'] as const;
export type ItemRole = (typeof itemRoles)[number];

/** The form's values: text as typed, the flags as ticked. */
export interface Values {
  code: string;
  name: string;
  description: string;
  categoryCode: string;
  unitCode: string;
  isPurchasable: boolean;
  isManufacturable: boolean;
  isConsumable: boolean;
  isSellable: boolean;
  isSerialized: boolean;
  standardCost: string;
  listPrice: string;
  reorderLevel: string;
  leadTimeDays: string;
}

/** The form's values from a saved item, or from the request a pending save is waiting to send again. */
export function formValues(source: Partial<ItemRequest> | undefined, format: Formatters): Values {
  return {
    code: source?.itemCode ?? '',
    name: source?.itemName ?? '',
    description: source?.description ?? '',
    categoryCode: source?.categoryCode ?? '',
    unitCode: source?.unitCode ?? '',
    isPurchasable: source?.isPurchasable ?? false,
    isManufacturable: source?.isManufacturable ?? false,
    isConsumable: source?.isConsumable ?? false,
    isSellable: source?.isSellable ?? false,
    isSerialized: source?.isSerialized ?? false,
    standardCost: format.numberInput(source?.standardCost),
    listPrice: format.numberInput(source?.listPrice),
    reorderLevel: format.numberInput(source?.reorderLevel),
    leadTimeDays: source?.leadTimeDays == null ? '' : String(source.leadTimeDays),
  };
}

/** Whether a number has more decimals than the column keeps: the database would round 12.345 to 12.35 unasked. */
export function tooManyDecimals(value: number, places: number): boolean {
  return Number(value.toFixed(places)) !== value;
}
