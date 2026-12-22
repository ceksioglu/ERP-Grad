import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate, useSearchParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { parseDecimal, useFormat } from '@/shared/format';
import { Button, DateField, Message, NumberField, PageHeader, SaveBar, SelectField, TextField } from '@/shared/ui';
import { purchasingKeys, useOrderReceipts, useOrders, type InvoiceRequest } from '../../common/queries';
import { idFrom, today } from '../../common/status';

interface LineValues {
  quantity: string;
  price: string;
  taxRate: string;
}

/**
 * Records a supplier invoice for an order, billing what was received and accepted. Without a price a line takes the
 * order price, and without a rate 20 % VAT. The three-way match on the invoice then compares it with the order and
 * the receipts. An invoice needs at least one line: the app has no way to add lines afterwards, and approval refuses an
 * invoice without any.
 */
export function NewInvoicePage() {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const canWrite = useCan('Write.Purchasing');
  const [search, setSearch] = useSearchParams();
  const save = useSave({
    id: 'purchasing.invoice.new',
    refresh: [purchasingKeys.all],
    onSaved: (created: { invoiceId: number }) => void navigate(`../${created.invoiceId}`, { replace: true }),
  });
  const pending = save.pending?.body as InvoiceRequest | undefined;
  const orderId = pending?.orderId ?? idFrom(search.get('orderId'));
  const orders = useOrders({ page: 1, pageSize: 200 });
  const receipts = useOrderReceipts(orderId);
  const [invoiceNo, setInvoiceNo] = useState(pending?.invoiceNo ?? '');
  const [issuedOn, setIssuedOn] = useState(pending?.issuedOn ?? today());
  const [dueOn, setDueOn] = useState(pending?.dueOn ?? '');
  const [lines, setLines] = useState<Record<number, LineValues>>(() =>
    Object.fromEntries(
      (pending?.lines ?? []).map((line) => [
        line.receiptLineId!,
        {
          quantity: format.numberInput(line.quantity),
          price: format.numberInput(line.unitPrice),
          taxRate: format.numberInput(line.taxRate),
        },
      ]),
    ),
  );
  const [errors, setErrors] = useState<Record<string, string>>({});

  // Only lines read for the chosen order can be sent; Retry doesn't need them, it sends the same request again.
  const ready = orderId === undefined || receipts.isSettled;
  const billable = receipts.receipts.flatMap((receipt) =>
    receipt.lines
      .map((line) => ({
        ...line,
        receiptNo: receipt.receiptNo,
        left: line.acceptedQuantity - line.billedQuantity,
      }))
      .filter((line) => line.left > 0),
  );
  const valuesOf = (id: number): LineValues => lines[id] ?? { quantity: '', price: '', taxRate: '' };
  const change = (id: number, field: keyof LineValues) => (event: { target: { value: string } }) =>
    setLines((previous) => ({ ...previous, [id]: { ...valuesOf(id), [field]: event.target.value } }));

  if (!canWrite) return <Navigate to=".." replace />;

  function submit(event: FormEvent) {
    event.preventDefault();
    if (!ready) return;
    const found: Record<string, string> = {};
    if (!orderId) found.orderId = t('shared:fields.required');
    if (!invoiceNo.trim()) found.invoiceNo = t('shared:fields.required');
    if (!issuedOn) found.issuedOn = t('shared:fields.required');
    const sending: NonNullable<InvoiceRequest['lines']> = [];
    for (const line of billable) {
      const values = valuesOf(line.receiptLineId);
      const quantity = parseDecimal(values.quantity);
      const price = parseDecimal(values.price);
      const taxRate = parseDecimal(values.taxRate);
      for (const [field, value] of [
        ['quantity', quantity],
        ['price', price],
        ['taxRate', taxRate],
      ] as const)
        if (value !== null && Number.isNaN(value)) found[`${field}.${line.receiptLineId}`] = t('shared:fields.number');
      if (quantity) sending.push({ receiptLineId: line.receiptLineId, quantity, unitPrice: price, taxRate });
    }
    if (sending.length === 0) found.lines = t('purchasing:invoices.noLines');
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    void save.save(
      saveRequest('post', '/api/supplier-invoices', {
        params: {},
        body: { orderId: orderId!, invoiceNo: invoiceNo.trim(), issuedOn, dueOn: dueOn || null, lines: sending },
      }),
    );
  }

  const api = save.fieldErrors;
  return (
    <div className="ui-stack">
      <PageHeader
        title={t('purchasing:invoices.newTitle')}
        description={t('purchasing:invoices.newDescription')}
        back=".."
      />
      <form className="ui-card ui-stack" onSubmit={submit} noValidate>
        <fieldset disabled={save.locked} className="ui-form">
          <SelectField
            label={t('purchasing:fields.order')}
            value={orderId ? String(orderId) : ''}
            onChange={(event) => {
              setSearch(event.target.value ? { orderId: event.target.value } : {}, { replace: true });
              setLines({});
              setErrors({});
            }}
            placeholder={t('purchasing:invoices.chooseOrder')}
            options={(orders.data?.items ?? [])
              .filter((order) => order.status !== 'DRAFT' && order.status !== 'CANCELLED')
              .map((order) => ({ value: String(order.orderId), label: `${order.orderNo} – ${order.supplierName}` }))}
            error={errors.orderId ?? api.orderId}
          />
          <TextField
            label={t('purchasing:invoices.fields.no')}
            value={invoiceNo}
            onChange={(event) => setInvoiceNo(event.target.value)}
            maxLength={50}
            error={errors.invoiceNo ?? api.invoiceNo}
          />
          <DateField
            label={t('purchasing:invoices.fields.issuedOn')}
            value={issuedOn}
            onChange={(event) => setIssuedOn(event.target.value)}
            error={errors.issuedOn ?? api.issuedOn}
          />
          <DateField
            label={t('purchasing:invoices.fields.dueOn')}
            hint={t('purchasing:invoices.dueOnHint')}
            value={dueOn}
            onChange={(event) => setDueOn(event.target.value)}
            optional
            error={api.dueOn}
          />
        </fieldset>
        {orderId && receipts.isPending && !receipts.isError && (
          <p className="ui-state" role="status">
            {t('shared:states.loading')}
          </p>
        )}
        {orderId && receipts.isError && (
          <Message
            tone="danger"
            action={
              <Button onClick={receipts.retry} busy={receipts.isFetching}>
                {t('shared:actions.retry')}
              </Button>
            }
          >
            {t('purchasing:invoices.receiptsFailed')}
          </Message>
        )}
        {orderId && !receipts.isPending && !receipts.isError && billable.length === 0 && (
          <Message tone="info">{t('purchasing:invoices.nothingToBill')}</Message>
        )}
        {billable.map((line) => (
          <fieldset key={line.receiptLineId} disabled={save.locked} className="ui-row">
            <legend>
              {t('purchasing:invoices.lineLegend', {
                receipt: line.receiptNo,
                item: line.itemCode,
                left: format.quantity(line.left),
              })}
            </legend>
            <NumberField
              label={t('purchasing:lines.quantity')}
              value={valuesOf(line.receiptLineId).quantity}
              onChange={change(line.receiptLineId, 'quantity')}
              optional
              error={errors[`quantity.${line.receiptLineId}`]}
            />
            <NumberField
              label={t('purchasing:orders.fields.unitPrice')}
              value={valuesOf(line.receiptLineId).price}
              onChange={change(line.receiptLineId, 'price')}
              optional
              error={errors[`price.${line.receiptLineId}`]}
            />
            <NumberField
              label={t('purchasing:invoices.fields.taxRate')}
              value={valuesOf(line.receiptLineId).taxRate}
              onChange={change(line.receiptLineId, 'taxRate')}
              optional
              error={errors[`taxRate.${line.receiptLineId}`]}
            />
          </fieldset>
        ))}
        {errors.lines && <Message tone="danger">{errors.lines}</Message>}
        <SaveBar save={save}>
          <Button type="submit" variant="primary" disabled={save.locked || !ready}>
            {t('purchasing:invoices.create')}
          </Button>
        </SaveBar>
      </form>
    </div>
  );
}
