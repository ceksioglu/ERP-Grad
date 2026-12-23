import { useQueryClient } from '@tanstack/react-query';
import { useCallback, useEffect, useState } from 'react';
import { usePrivatePayments } from './use-private-payments';
import { orderKeys } from '../orders/queries';

/** The payment dialog that's open: for a new payment, a refund, or taking a payment back. */
export type PaymentDialog =
  { kind: 'record' } | { kind: 'refund' } | { kind: 'takeBack' | 'takeBackRefund'; paymentId: number };

/**
 * The actions done to an invoice's payments. One without a clear answer reopens its own dialog after a reload, with
 * Retry. After a refusal everything is read again: someone else may have recorded a payment meanwhile.
 */
export function usePaymentSaves(orderId: number, invoiceId: number) {
  const [dialog, setDialog] = useState<PaymentDialog | null>(null);
  const client = useQueryClient();
  const onSaved = () => setDialog(null);
  const privateSaves = usePrivatePayments(orderId, invoiceId, onSaved);
  const { record, takeBack, refund, takeBackRefund } = privateSaves;
  const saves = [record, takeBack, refund, takeBackRefund];

  const refused = saves.some((save) => save.status === 'refused');
  useEffect(() => {
    if (refused) void client.invalidateQueries({ queryKey: orderKeys.one(orderId) });
  }, [refused, client, orderId]);

  const waiting: PaymentDialog | null = record.pending
    ? { kind: 'record' }
    : refund.pending
      ? { kind: 'refund' }
      : takeBack.pending
        ? { kind: 'takeBack', paymentId: Number(takeBack.pending.params?.path?.paymentId) }
        : takeBackRefund.pending
          ? { kind: 'takeBackRefund', paymentId: Number(takeBackRefund.pending.params?.path?.refundId) }
          : null;

  return {
    record,
    takeBack,
    takeBackRefund,
    refund,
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
    locked: privateSaves.locked,
    notice: privateSaves.notice,
  };
}
