import { useFormat } from '@/shared/format';
import { useCustomer, useItem } from './queries';
import { itemLabel } from './values';

/** The customer's name, or the ID alone until it comes. */
export function CustomerName({ id }: { id: number }) {
  return <>{useCustomer(id)?.customerName ?? `#${id}`}</>;
}

/** "MM-0002 – Chair", or the ID alone until it comes. */
export function ItemName({ id }: { id: number }) {
  const item = useItem(id);
  return <>{item ? itemLabel(item) : `#${id}`}</>;
}

/** A quantity in the item's unit. */
export function ItemQuantity({ itemId, value }: { itemId: number; value: number | undefined }) {
  const format = useFormat();
  return <>{format.quantity(value, useItem(itemId)?.unitLabel)}</>;
}
