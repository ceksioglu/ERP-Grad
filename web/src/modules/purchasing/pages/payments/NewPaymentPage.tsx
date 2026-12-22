import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate, useSearchParams } from 'react-router';
import { saveRequest, useSave, type TypedSaveRequest } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { parseDecimal, useFormat } from '@/shared/format';
import {
  Button,
  DateField,
  Dialog,
  Message,
  NumberField,
  PageHeader,
  SaveBar,
  SelectField,
  TextField,
} from '@/shared/ui';
import {
  purchasingKeys,
  settled,
  useInvoice,
  useInvoices,
  useSuppliers,
  type PaymentRequest,
} from '../../common/queries';
import { idFrom, today } from '../../common/status';

const methods = ['BANK_TRANSFER', 'EFT', 'CHECK', 'CREDIT_CARD', 'CASH'];
const types = ['PAYMENT', 'REFUND'];

/**
 * Pays approved invoices of one supplier, or records a refund after an overpayment. Each invoice gets the amount
 * typed next to it; the API checks them against the balance due and the payment's amount.
 */
export function NewPaymentPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const canWrite = useCan('Write.Purchasing');
  const [search] = useSearchParams();
  const save = useSave({
    id: 'purchasing.payment.new',
    refresh: [purchasingKeys.all],
    onSaved: (created: { paymentId: number }) => void navigate(`../${created.paymentId}`, { replace: true }),
  });
  const pending = save.pending?.body as PaymentRequest | undefined;
  const fromInvoice = useInvoice(pending ? undefined : idFrom(search.get('invoiceId')));
  const suppliers = useSuppliers();
  const [chosenSupplier, setSupplierId] = useState(pending?.supplierId ? String(pending.supplierId) : '');
  // Opened from an invoice: its supplier, and its balance as the amount to pay.
  const supplierId = chosenSupplier || (fromInvoice.data ? String(fromInvoice.data.supplierId) : '');
  const [paymentType, setPaymentType] = useState(pending?.paymentType ?? 'PAYMENT');
  const [paidOn, setPaidOn] = useState(pending?.paidOn ?? today());
  const [method, setMethod] = useState(pending?.paymentMethod ?? 'BANK_TRANSFER');
  const [bankReference, setBankReference] = useState(pending?.bankReference ?? '');
  const [typedAmount, setAmount] = useState<string | null>(pending ? format.numberInput(pending.amount) : null);
  const [typedAllocations, setAllocations] = useState<Record<number, string> | null>(
    pending
      ? Object.fromEntries(
          (pending.allocations ?? []).map((line) => [line.invoiceId!, format.numberInput(line.amount)]),
        )
      : null,
  );
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [confirming, setConfirming] = useState<{
    request: TypedSaveRequest<{ paymentId: number }>;
    invoices: ReturnType<typeof useInvoices>['data'];
  } | null>(null);
  const invoices = useInvoices(
    // A payment goes to approved invoices; a refund to any overpaid one, even if it was disputed since.
    {
      supplierId: idFrom(supplierId),
      status: paymentType === 'REFUND' ? undefined : 'APPROVED',
      page: 1,
      pageSize: 200,
    },
    !!supplierId,
  );
  const refund = paymentType === 'REFUND';
  // The list hook keeps the previous supplier's (or type's) invoices while the next ones load: never offer those.
  const loading = !!supplierId && (invoices.isPending || invoices.isPlaceholderData);
  // Only invoices read for this supplier can be sent; Retry doesn't need them, it sends the same request again.
  const ready = !supplierId || settled(invoices);
  const payable = (invoices.isPlaceholderData ? [] : (invoices.data?.items ?? [])).filter((invoice) =>
    refund ? invoice.balanceDue < 0 : invoice.balanceDue > 0,
  );
  const preset = fromInvoice.data;
  const allocations =
    typedAllocations ??
    (preset ? { [preset.invoiceId]: format.numberInput(preset.balanceDue) } : ({} as Record<number, string>));
  const amount = typedAmount ?? (preset ? format.numberInput(preset.balanceDue) : '');

  if (!canWrite) return <Navigate to=".." replace />;

  function submit(event: FormEvent) {
    event.preventDefault();
    if (!ready || save.locked) return;
    const found: Record<string, string> = {};
    const total = parseDecimal(amount);
    if (!supplierId) found.supplierId = t('shared:fields.required');
    if (total === null) found.amount = t('shared:fields.required');
    else if (Number.isNaN(total)) found.amount = t('shared:fields.number');
    const sending: PaymentRequest['allocations'] = [];
    const currencies = new Set<string>();
    for (const invoice of payable) {
      const value = parseDecimal(allocations[invoice.invoiceId] ?? '');
      if (value !== null && Number.isNaN(value)) found[`invoice.${invoice.invoiceId}`] = t('shared:fields.number');
      else if (value) {
        sending.push({ invoiceId: invoice.invoiceId, amount: value });
        currencies.add(invoice.currencyCode);
      }
    }
    if (currencies.size > 1) found.allocations = t('purchasing:payments.oneCurrency');
    if (supplierId && sending.length === 0 && Object.keys(found).length === 0)
      found.allocations = t('purchasing:payments.noAllocations');
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    setConfirming({
      invoices: invoices.data,
      request: saveRequest('post', '/api/supplier-payments', {
        params: {},
        body: {
          supplierId: Number(supplierId),
          paymentType,
          paidOn,
          paymentMethod: method,
          currencyCode: [...currencies][0]!,
          amount: total!,
          bankReference: bankReference.trim() || null,
          allocations: sending,
        },
      }),
    });
  }

  const api = save.fieldErrors;
  const failed = (
    <Message
      tone="danger"
      action={
        <Button onClick={() => void invoices.refetch()} busy={invoices.isFetching}>
          {t('shared:actions.retry')}
        </Button>
      }
    >
      {t('purchasing:payments.invoicesFailed')}
    </Message>
  );
  return (
    <div className="ui-stack">
      <PageHeader title={t('purchasing:payments.newTitle')} back=".." />
      <form className="ui-card ui-stack" onSubmit={submit} noValidate>
        <fieldset disabled={save.locked} className="ui-form">
          <SelectField
            label={t('purchasing:fields.supplier')}
            value={supplierId}
            onChange={(event) => {
              setSupplierId(event.target.value);
              setAllocations({});
              setAmount('');
              setErrors({});
            }}
            placeholder={t('purchasing:fields.chooseSupplier')}
            options={(suppliers.data?.items ?? []).map((supplier) => ({
              value: String(supplier.supplierId),
              label: supplier.supplierName,
            }))}
            error={errors.supplierId ?? api.supplierId}
          />
          <SelectField
            label={t('purchasing:payments.fields.type')}
            value={paymentType}
            onChange={(event) => {
              setPaymentType(event.target.value);
              setAllocations({});
              setAmount('');
              setErrors({});
            }}
            options={types.map((code) => ({ value: code, label: t(`purchasing:payments.types.${code}`) }))}
            error={api.paymentType}
          />
          <DateField
            label={t('purchasing:payments.fields.paidOn')}
            value={paidOn}
            onChange={(event) => setPaidOn(event.target.value)}
            error={api.paidOn}
          />
          <SelectField
            label={t('purchasing:payments.fields.method')}
            value={method}
            onChange={(event) => setMethod(event.target.value)}
            options={methods.map((code) => ({ value: code, label: t(`purchasing:payments.methods.${code}`) }))}
            error={api.paymentMethod}
          />
          <NumberField
            label={t('purchasing:payments.fields.amount')}
            value={amount}
            onChange={(event) => setAmount(event.target.value)}
            error={errors.amount ?? api.amount}
          />
          <TextField
            label={t('purchasing:payments.fields.bankReference')}
            value={bankReference}
            onChange={(event) => setBankReference(event.target.value)}
            optional
            maxLength={64}
            error={api.bankReference}
          />
        </fieldset>
        {loading && (
          <p className="ui-state" role="status">
            {t('shared:states.loading')}
          </p>
        )}
        {supplierId && invoices.isError && failed}
        {supplierId && invoices.isSuccess && !loading && payable.length === 0 && (
          <Message tone="info">{t(`purchasing:payments.${refund ? 'nothingToRefund' : 'nothingToPay'}`)}</Message>
        )}
        {payable.length > 0 && (
          <fieldset disabled={save.locked} className="ui-form">
            <legend>{t('purchasing:payments.allocationsTitle')}</legend>
            {payable.map((invoice) => (
              <NumberField
                key={invoice.invoiceId}
                label={t('purchasing:payments.allocationLabel', {
                  no: invoice.invoiceNo,
                  balance: format.money(invoice.balanceDue, invoice.currencyCode),
                })}
                value={allocations[invoice.invoiceId] ?? ''}
                onChange={(event) => setAllocations({ ...allocations, [invoice.invoiceId]: event.target.value })}
                optional
                error={errors[`invoice.${invoice.invoiceId}`]}
              />
            ))}
          </fieldset>
        )}
        {errors.allocations && <Message tone="danger">{errors.allocations}</Message>}
        <SaveBar save={save}>
          <Button type="submit" variant="primary" disabled={save.locked || !ready}>
            {t('purchasing:payments.create')}
          </Button>
        </SaveBar>
      </form>
      {confirming && (
        <Dialog
          title={t('purchasing:payments.confirmTitle')}
          onClose={() => setConfirming(null)}
          actions={
            <>
              <Button onClick={() => setConfirming(null)}>{t('shared:actions.cancel')}</Button>
              <Button
                variant="primary"
                disabled={!ready || save.locked || confirming.invoices !== invoices.data}
                onClick={() => {
                  if (!ready || save.locked || confirming.invoices !== invoices.data) return;
                  const request = confirming.request;
                  setConfirming(null);
                  void save.save(request);
                }}
              >
                {t('purchasing:payments.create')}
              </Button>
            </>
          }
        >
          {t('purchasing:payments.confirmMessage')}
          {invoices.isError && failed}
          {ready && confirming.invoices !== invoices.data && (
            <Message tone="warning">{t('purchasing:reviewChanged')}</Message>
          )}
        </Dialog>
      )}
    </div>
  );
}
