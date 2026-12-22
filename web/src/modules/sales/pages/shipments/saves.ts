import { useQueryClient } from '@tanstack/react-query';
import { useCallback, useEffect, useState } from 'react';
import { useSave, type Save } from '@/shared/api/saves';
import { orderKeys } from '../orders/queries';
import { stockKey } from './queries';

/** The shipment dialog that's open. */
export type Dialog =
  { kind: 'prepare' } | { kind: 'complete'; documentId: number } | { kind: 'handOver'; documentId: number };

/**
 * The three things done to an order's shipments. One without a clear answer reopens its own dialog after a reload, with
 * Retry. After a refusal everything is read again: someone else may have shipped meanwhile.
 */
export function useShipmentSaves(orderId: number) {
  const [dialog, setDialog] = useState<Dialog | null>(null);
  const client = useQueryClient();
  const refresh = [orderKeys.one(orderId), stockKey];
  const onSaved = () => setDialog(null);
  const prepare = useSave({ id: `sales.order.${orderId}.shipment-prepare`, refresh, onSaved });
  const complete = useSave({ id: `sales.order.${orderId}.shipment-complete`, refresh, onSaved });
  const handOver = useSave({ id: `sales.order.${orderId}.shipment-hand-over`, refresh, onSaved });
  const saves = { prepare, complete, handOver };

  const refused = Object.values(saves).some((save) => save.status === 'refused');
  useEffect(() => {
    if (!refused) return;
    void client.invalidateQueries({ queryKey: orderKeys.one(orderId) });
    void client.invalidateQueries({ queryKey: stockKey });
  }, [refused, client, orderId]);

  const documentId = (save: Save<unknown>) => Number(save.pending?.params?.path?.documentId);
  const waiting: Dialog | null = prepare.pending
    ? { kind: 'prepare' }
    : complete.pending
      ? { kind: 'complete', documentId: documentId(complete) }
      : handOver.pending
        ? { kind: 'handOver', documentId: documentId(handOver) }
        : null;

  /** Takes away the messages of what has finished, so only the latest action's shows. */
  function clearFinished(which: Save<unknown>['status'][] = ['saved', 'refused']) {
    for (const save of Object.values(saves)) if (which.includes(save.status)) save.reset();
  }

  return {
    ...saves,
    dialog: dialog ?? waiting,
    open(next: Dialog) {
      clearFinished();
      setDialog(next);
    },
    close() {
      clearFinished(['refused']); // a refusal belongs to the dialog that was closed
      setDialog(null);
    },
    /** Closes a dialog that no longer applies, and keeps a refusal: it may say why. */
    dismiss: useCallback(() => setDialog(null), []),
    locked: prepare.locked || complete.locked || handOver.locked,
  };
}
