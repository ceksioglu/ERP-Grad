import type { components } from '@/shared/api/generated/schema';
import type { Formatters } from '@/shared/format';
import type { BadgeTone } from '@/shared/ui';
import type { Item } from '../stock/values';

export type Transfer = components['schemas']['TransferDetails'];
export type TransferRequest = components['schemas']['TransferRequest'];
export type Unit = components['schemas']['ItemUnitDetails'];

/** The new transfer form's values, as typed. */
export interface TransferValues {
  itemId: string;
  fromLocationId: string;
  toLocationId: string;
  quantity: string;
  movedOn: string;
  note: string;
  /** For a serial-numbered item, in place of the quantity: one for each unit that moves. */
  serialNumbers: string[];
}

/** The form's values, empty or from the request a pending save is waiting to send again. */
export function transferValues(source: Partial<TransferRequest> | undefined, format: Formatters): TransferValues {
  return {
    itemId: source?.itemId ? String(source.itemId) : '',
    fromLocationId: source?.fromLocationId ? String(source.fromLocationId) : '',
    toLocationId: source?.toLocationId ? String(source.toLocationId) : '',
    quantity: format.numberInput(source?.quantity),
    movedOn: source?.movedOn ?? '',
    note: source?.note ?? '',
    serialNumbers: source?.serialNumbers ?? [],
  };
}

/**
 * What keeps the chosen units from moving on that day: they left meanwhile, or came after it. Without a day the
 * transfer is dated today, and every unit here came by today.
 */
export function unavailable(chosen: readonly string[], here: readonly Unit[], movedOn: string) {
  const since = new Map(here.map((unit) => [unit.serialNumber, unit.locatedSince]));
  return {
    gone: chosen.filter((serial) => !since.has(serial)),
    notYet: movedOn === '' ? [] : chosen.filter((serial) => (since.get(serial) ?? '') > movedOn),
  };
}

export function transferTone(reversed: boolean): BadgeTone {
  return reversed ? 'neutral' : 'success';
}

/**
 * Each item's unit label, from the items list: a transfer names its item but not its unit. Empty until the items
 * arrive, and the quantity shows without a unit meanwhile.
 */
export function unitsOf(items: Item[] | undefined): Map<number, string> {
  return new Map((items ?? []).map((item) => [item.itemId, item.unitLabel]));
}
