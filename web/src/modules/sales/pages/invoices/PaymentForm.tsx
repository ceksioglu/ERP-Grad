import { useId, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { PrivatePaymentSave } from './use-private-payments';
import { parseDecimal, useFormat } from '@/shared/format';
import { Button, DateField, Dialog, Message, NumberField, TextField } from '@/shared/ui';
import { FormDialog } from '../shipments/FormDialog';
import type { PaymentRequest } from './values';

/** The number and day of a payment, a refund, or taking a payment back; and for the first two, how much. */
export function PaymentForm({
  title,
  message,
  submitLabel,
  earliest,
  today,
  most,
  amountHint,
  overMost,
  save,
  blocked,
  recoverBlocked,
  recoveryNotice,
  onSubmit,
  onClose,
}: {
  title: string;
  message: ReactNode;
  submitLabel: string;
  /** The first day it can have: the invoice's, that of the payment taken back, or the last entry a refund depends on. */
  earliest: string;
  /** By the API's clock; it takes no later day. Empty until it's known. */
  today: string;
  /** The most that can be paid or given back. Taking a payment back always takes all of it, so it has none. */
  most?: number;
  amountHint?: string;
  /** The message for more than that. */
  overMost?: string;
  save: PrivatePaymentSave;
  blocked: boolean;
  recoverBlocked: boolean;
  recoveryNotice: 'foreign' | 'unsafe' | 'ambiguous' | 'mismatch' | 'verify' | null;
  onSubmit: (values: Omit<PaymentRequest, 'amount'> & { amount: number | undefined }) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const pending = save.pending?.body as Partial<PaymentRequest> | undefined;
  const [paymentNo, setPaymentNo] = useState(pending?.paymentNo ?? '');
  // Nothing typed yet means today and all of the amount, also when those arrive or change while the dialog is open.
  const [typedDay, setPaidOn] = useState(pending?.paidOn);
  const [typedAmount, setAmount] = useState(
    pending?.amount === undefined ? undefined : format.numberInput(pending.amount),
  );
  const [errors, setErrors] = useState<Partial<Record<keyof PaymentRequest, string>>>({});
  const formId = useId();
  const paidOn = typedDay ?? (save.reentry ? '' : today);
  const amount = typedAmount ?? (save.reentry ? '' : format.numberInput(most));

  function submit() {
    const found: typeof errors = {};
    const required = t('shared:fields.required');
    if (!paymentNo.trim()) found.paymentNo = required;
    if (!paidOn) found.paidOn = required;
    else if (!save.reentry && paidOn < earliest)
      found.paidOn = t('sales:payments.tooEarly', { date: format.date(earliest) });
    else if (!save.reentry && today && paidOn > today) found.paidOn = t('sales:payments.future');
    const value = most === undefined ? undefined : parseDecimal(amount);
    if (value === null) found.amount = required;
    else if (value !== undefined) {
      if (Number.isNaN(value)) found.amount = t('shared:fields.number');
      else if (value <= 0) found.amount = t('sales:payments.positive');
      else if (!save.reentry && value > most!) found.amount = overMost;
      else if (!/^\d+(\.\d{1,2})?$/.test(String(value))) found.amount = t('sales:payments.cents');
    }
    setErrors(found);
    if (Object.keys(found).length === 0) onSubmit({ paymentNo: paymentNo.trim(), paidOn, amount: value ?? undefined });
  }

  const api = save.fieldErrors;
  const taken = save.problem?.code === 'sales_payment_no_taken' ? t('sales:payments.numberTaken') : undefined;
  if (save.reentry)
    return (
      <Dialog
        title={title}
        onClose={() => {}}
        actions={
          <Button type="submit" form={formId} variant="primary" disabled={recoverBlocked}>
            {t('sales:payments.privacy.recover')}
          </Button>
        }
      >
        <form
          id={formId}
          className="ui-stack"
          noValidate
          onSubmit={(event) => {
            event.preventDefault();
            if (!recoverBlocked) submit();
          }}
        >
          <Message tone="warning">
            {t(most === undefined ? 'sales:payments.privacy.reenterReversal' : 'sales:payments.privacy.reenter')}
          </Message>
          {recoveryNotice && <Message tone="warning">{t(`sales:payments.privacy.${recoveryNotice}`)}</Message>}
          <TextField
            label={t('sales:payments.number')}
            value={paymentNo}
            maxLength={32}
            error={errors.paymentNo}
            onChange={(event) => setPaymentNo(event.target.value)}
          />
          <DateField
            label={t('sales:payments.paidOn')}
            value={paidOn}
            error={errors.paidOn}
            onChange={(event) => setPaidOn(event.target.value)}
          />
          {most !== undefined && (
            <NumberField
              label={t('sales:payments.amount')}
              value={amount}
              error={errors.amount}
              onChange={(event) => setAmount(event.target.value)}
            />
          )}
        </form>
      </Dialog>
    );
  return (
    <FormDialog
      title={title}
      save={save}
      submitLabel={submitLabel}
      blocked={blocked}
      onSubmit={submit}
      onClose={onClose}
    >
      <p>{message}</p>
      {recoveryNotice && <Message tone="warning">{t(`sales:payments.privacy.${recoveryNotice}`)}</Message>}
      <TextField
        label={t('sales:payments.number')}
        hint={t('sales:payments.numberHint')}
        value={paymentNo}
        onChange={(event) => setPaymentNo(event.target.value)}
        maxLength={32}
        error={errors.paymentNo ?? api.paymentNo ?? taken}
      />
      <DateField
        label={t('sales:payments.paidOn')}
        value={paidOn}
        min={earliest}
        max={today || undefined}
        onChange={(event) => setPaidOn(event.target.value)}
        error={errors.paidOn ?? api.paidOn}
      />
      {most !== undefined && (
        <NumberField
          label={t('sales:payments.amount')}
          hint={amountHint}
          value={amount}
          onChange={(event) => setAmount(event.target.value)}
          error={errors.amount ?? api.amount}
        />
      )}
    </FormDialog>
  );
}
