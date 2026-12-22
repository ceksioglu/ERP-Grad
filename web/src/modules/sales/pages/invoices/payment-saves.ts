import { useQueryClient } from '@tanstack/react-query';
import { useCallback, useEffect, useState } from 'react';
import { useSave } from '@/shared/api/saves';
import { orderKeys } from '../orders/queries';

/** The payment dialog that's open: for a new payment, or for taking one back. */
export type PaymentDialog = { kind: 'record' } | { kind: 'takeBack'; paymentId: number };

/**
 * The two things done to an invoice's payments. One without a clear answer reopens its own dialog after a reload, with
 * Retry. After a refusal everything is read again: someone else may have recorded a payment meanwhile.
 */
export function usePaymentSaves(orderId: number, invoiceId: number) {
  const [dialog, setDialog] = useState<PaymentDialog | null>(null);
  const client = useQueryClient();
  const refresh = [orderKeys.one(orderId)];
  const onSaved = () => setDialog(null);
  const record = useSave({ id: `sales.invoice.${invoiceId}.payment`, refresh, onSaved });
  const takeBack = useSave({ id: `sales.invoice.${invoiceId}.payment-take-back`, refresh, onSaved });
  const saves = [record, takeBack];

  const refused = saves.some((save) => save.status === 'refused');
  useEffect(() => {
    if (refused) void client.invalidateQueries({ queryKey: orderKeys.one(orderId) });
  }, [refused, client, orderId]);

  const waiting: PaymentDialog | null = record.pending
    ? { kind: 'record' }
    : takeBack.pending
      ? { kind: 'takeBack', paymentId: Number(takeBack.pending.params?.path?.paymentId) }
      : null;

  return {
    record,
    takeBack,
    dialog: dialog ?? waiting,
    open(next: PaymentDialog) {
      // Only the latest action's message shows.
      for (const save of saves) if (save.status === 'saved' || save.status === 'refused') save.reset();
      setDialog(next);
    },
    close() {
      for (const save of saves) if (save.status === 'refused') save.reset(); // it belongs to the closed dialog
      setDialog(null);
    },
    /** Closes a dialog that no longer applies, and keeps a refusal: it may say why. */
    dismiss: useCallback(() => setDialog(null), []),
    locked: record.locked || takeBack.locked,
  };
}
