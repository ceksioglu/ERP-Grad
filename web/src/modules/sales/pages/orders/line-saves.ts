import { useState } from 'react';
import { useSave } from '@/shared/api/saves';
import { orderKeys } from './queries';
import type { OrderLine } from './values';

/** The line dialog that's open: for a new line, or for a change to a saved one. */
export type Editing = { kind: 'new' } | { kind: 'change'; line: OrderLine };

/**
 * Saving and removing a draft's lines. The order's page holds this, not its lines section, because confirming has to
 * wait for it: an order confirmed while a line change is still on its way could keep a line that was meant to go.
 */
export function useLineSaves(orderId: number) {
  const [editing, setEditing] = useState<Editing | null>(null);
  const line = useSave({
    id: `sales.order.${orderId}.line`,
    refresh: [orderKeys.one(orderId)],
    onSaved: () => setEditing(null),
  });
  const remove = useSave({ id: `sales.order.${orderId}.line-remove`, refresh: [orderKeys.one(orderId)] });
  return { editing, setEditing, line, remove, locked: line.locked || remove.locked };
}

export type LineSaves = ReturnType<typeof useLineSaves>;
