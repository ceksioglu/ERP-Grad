import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { parseDecimal, useFormat } from '@/shared/format';
import { DateField, NumberField, TextField } from '@/shared/ui';
import { FormDialog } from '../shipments/FormDialog';
import type { PaymentRequest } from './values';

/** The number and day of a payment, or of taking one back; and for a payment, how much came in. */
export function PaymentForm({
  title,
  message,
  submitLabel,
  earliest,
  today,
  balance,
  currency,
  save,
  blocked,
  onSubmit,
  onClose,
}: {
  title: string;
  message: ReactNode;
  submitLabel: string;
  /** The invoice's day, or the day of the payment that's taken back. */
  earliest: string;
  /** By the API's clock; it takes no later day. Empty until it's known. */
  today: string;
  /** The most that can be paid. Taking a payment back always takes all of it, so it has none. */
  balance?: number;
  currency: string;
  save: Save<unknown>;
  blocked: boolean;
  onSubmit: (values: Omit<PaymentRequest, 'amount'> & { amount: number | undefined }) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const pending = save.pending?.body as Partial<PaymentRequest> | undefined;
  const [paymentNo, setPaymentNo] = useState(pending?.paymentNo ?? '');
  // Nothing typed yet means today and the whole balance, also when those arrive or change while the dialog is open.
  const [typedDay, setPaidOn] = useState(pending?.paidOn);
  const [typedAmount, setAmount] = useState(
    pending?.amount === undefined ? undefined : format.numberInput(pending.amount),
  );
  const [errors, setErrors] = useState<Partial<Record<keyof PaymentRequest, string>>>({});
  const paidOn = typedDay ?? today;
  const amount = typedAmount ?? format.numberInput(balance);

  function submit() {
    const found: typeof errors = {};
    const required = t('shared:fields.required');
    if (!paymentNo.trim()) found.paymentNo = required;
    if (!paidOn) found.paidOn = required;
    else if (paidOn < earliest) found.paidOn = t('sales:payments.tooEarly', { date: format.date(earliest) });
    else if (today && paidOn > today) found.paidOn = t('sales:payments.future');
    const value = balance === undefined ? undefined : parseDecimal(amount);
    if (value === null) found.amount = required;
    else if (value !== undefined) {
      if (Number.isNaN(value)) found.amount = t('shared:fields.number');
      else if (value <= 0) found.amount = t('sales:payments.positive');
      else if (value > balance!) found.amount = t('sales:payments.overBalance');
      else if (!/^\d+(\.\d{1,2})?$/.test(String(value))) found.amount = t('sales:payments.cents');
    }
    setErrors(found);
    if (Object.keys(found).length === 0) onSubmit({ paymentNo: paymentNo.trim(), paidOn, amount: value ?? undefined });
  }

  const api = save.fieldErrors;
  const taken = save.problem?.code === 'sales_payment_no_taken' ? t('sales:payments.numberTaken') : undefined;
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
      {balance !== undefined && (
        <NumberField
          label={t('sales:payments.amount')}
          hint={t('sales:payments.amountHint', { balance: format.money(balance, currency) })}
          value={amount}
          onChange={(event) => setAmount(event.target.value)}
          error={errors.amount ?? api.amount}
        />
      )}
    </FormDialog>
  );
}
