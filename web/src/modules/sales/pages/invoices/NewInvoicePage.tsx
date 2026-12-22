import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate, useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { parseDecimal, useFormat } from '@/shared/format';
import {
  Button,
  DateField,
  Dialog,
  Message,
  NumberField,
  PageHeader,
  QueryView,
  SaveBar,
  TextField,
} from '@/shared/ui';
import { orderKeys, useItems, useOrder } from '../orders/queries';
import { itemLabel, type Order, type OrderLine } from '../orders/values';
import { apiToday, billable, usualDueDate, type InvoiceRequest } from './values';

/** An invoice for what an order has shipped and not invoiced yet: all of it, unless less is typed. */
export function NewInvoicePage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const canWrite = useCan('Write.Sales');
  const order = useOrder(id);
  if (!canWrite) return <Navigate to=".." replace />;
  return (
    <QueryView query={order}>
      {(details) => (
        <div className="ui-stack">
          <PageHeader
            title={t('sales:invoices.newTitle', { number: details.orderNo })}
            description={t('sales:invoices.newDescription')}
            back=".."
          />
          <InvoiceForm order={details} reloading={order.fetchStatus !== 'idle'} />
        </div>
      )}
    </QueryView>
  );
}

interface Errors {
  invoiceNo?: string;
  issuedOn?: string;
  dueOn?: string;
  /** Nothing to invoice was typed at all. */
  lines?: string;
  /** Per order line. */
  quantity: Record<number, string>;
}

/** `reloading`: the order is being read again. What can be invoiced comes from it, so nothing is sent meanwhile. */
function InvoiceForm({ order, reloading }: { order: Order; reloading: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const client = useQueryClient();
  const items = useItems().data?.items;
  const save = useSave<{ invoiceId: number }>({
    id: `sales.order.${order.orderId}.invoice-new`,
    refresh: [orderKeys.one(order.orderId)],
    onSaved: (created) => void navigate(`../invoices/${created.invoiceId}`, { replace: true }),
  });
  const pending = save.pending?.body as InvoiceRequest | undefined;
  const pendingQuantity = (line: OrderLine) =>
    pending?.lines.find((one) => one.orderLineId === line.orderLineId)?.quantity;
  const today = apiToday(order) ?? '';

  const [invoiceNo, setInvoiceNo] = useState(pending?.invoiceNo ?? '');
  const [issuedOn, setIssuedOn] = useState(pending?.issuedOn ?? today);
  const [dueOn, setDueOn] = useState(pending?.dueOn ?? (today && usualDueDate(today)));
  // Only what was typed, or is on its way. A line that nobody touched follows what the order has left to invoice.
  const [typed, setTyped] = useState<Record<number, string>>(() =>
    pending
      ? Object.fromEntries(order.lines.map((line) => [line.orderLineId, format.numberInput(pendingQuantity(line))]))
      : {},
  );
  const [errors, setErrors] = useState<Errors>({ quantity: {} });
  // The invoice the open question is about. Only that one is sent.
  const [asking, setAsking] = useState<InvoiceRequest>();
  const [changed, setChanged] = useState(false);

  // A pending save's own lines stay listed: if it was saved, they may have nothing left to invoice.
  const lines = order.lines.filter((line) => billable(line) > 0 || pendingQuantity(line) !== undefined);
  const textOf = (line: OrderLine) => typed[line.orderLineId] ?? format.numberInput(billable(line));
  const nameOf = (line: OrderLine) => {
    const item = items?.find((one) => one.itemId === line.itemId);
    return { name: item ? itemLabel(item) : `#${line.itemId}`, unit: item?.unitLabel };
  };

  // Something else may have been shipped, taken back or invoiced meanwhile.
  const refused = save.status === 'refused';
  useEffect(() => {
    if (refused) void client.invalidateQueries({ queryKey: orderKeys.one(order.orderId) });
  }, [refused, client, order.orderId]);

  /** The request, checked against the order as it is now; or nothing, with the reasons at their fields. */
  function check(): InvoiceRequest | undefined {
    const found: Errors = { quantity: {} };
    const required = t('shared:fields.required');
    if (!invoiceNo.trim()) found.invoiceNo = required;
    if (!issuedOn) found.issuedOn = required;
    else if (today && issuedOn > today) found.issuedOn = t('sales:invoices.future');
    else if (issuedOn < order.orderedOn)
      found.issuedOn = t('sales:invoices.beforeOrder', { date: format.date(order.orderedOn) });
    if (!dueOn) found.dueOn = required;
    else if (dueOn < issuedOn) found.dueOn = t('sales:invoices.dueBefore');
    const request: InvoiceRequest['lines'] = [];
    for (const line of lines) {
      const quantity = parseDecimal(textOf(line));
      if (quantity === null || quantity === 0) continue; // not on this invoice
      if (Number.isNaN(quantity)) found.quantity[line.orderLineId] = t('shared:fields.number');
      else if (quantity < 0 || quantity > billable(line))
        found.quantity[line.orderLineId] = t('sales:invoices.overAvailable', {
          quantity: format.quantity(billable(line), nameOf(line).unit),
        });
      else request.push({ orderLineId: line.orderLineId, quantity });
    }
    const wrongLines = Object.keys(found.quantity).length > 0;
    if (request.length === 0 && !wrongLines) found.lines = t('sales:invoices.noLines');
    setErrors(found);
    if (found.invoiceNo || found.issuedOn || found.dueOn || found.lines || wrongLines) return undefined;
    return { invoiceNo: invoiceNo.trim(), issuedOn, dueOn, lines: request };
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    if (save.locked || reloading) return;
    setChanged(false);
    setAsking(check());
  }

  /**
   * Checked once more: the order may have been read again while the question was open. If the invoice is another one now,
   * it's shown first and asked again, not sent: nobody agreed to that one.
   */
  function issue() {
    const agreed = JSON.stringify(asking);
    setAsking(undefined);
    const body = check();
    if (!body) return;
    if (JSON.stringify(body) !== agreed) {
      setChanged(true);
      return;
    }
    const params = { path: { orderId: order.orderId } };
    void save.save(saveRequest('post', '/api/sales-orders/{orderId}/invoices', { params, body }));
  }

  if (lines.length === 0 && save.status === 'idle')
    return <p className="ui-card ui-state">{t('sales:invoices.nothing')}</p>;

  const api = save.fieldErrors;
  const taken = save.problem?.code === 'sales_invoice_no_taken' ? t('sales:invoices.numberTaken') : undefined;
  return (
    <form className="ui-card ui-stack" onSubmit={submit} noValidate>
      <fieldset disabled={save.locked} className="ui-form">
        <TextField
          label={t('sales:invoices.number')}
          value={invoiceNo}
          onChange={(event) => setInvoiceNo(event.target.value)}
          maxLength={24}
          hint={t('sales:invoices.numberHint')}
          error={errors.invoiceNo ?? api.invoiceNo ?? taken}
        />
        <DateField
          label={t('sales:invoices.issuedOn')}
          value={issuedOn}
          max={today || undefined}
          onChange={(event) => setIssuedOn(event.target.value)}
          hint={t('sales:invoices.issuedOnHint')}
          error={errors.issuedOn ?? api.issuedOn}
        />
        <DateField
          label={t('sales:invoices.dueOn')}
          value={dueOn}
          onChange={(event) => setDueOn(event.target.value)}
          error={errors.dueOn ?? api.dueOn}
        />
        {lines.map((line) => {
          const { name, unit } = nameOf(line);
          return (
            <NumberField
              key={line.orderLineId}
              label={t('sales:invoices.lineQuantity', { no: line.lineNo, item: name })}
              hint={t('sales:invoices.available', {
                quantity: format.quantity(billable(line), unit),
                price: format.money(line.unitPrice, order.currencyCode),
                rate: format.quantity(line.taxRate),
              })}
              value={textOf(line)}
              onChange={(event) => setTyped((previous) => ({ ...previous, [line.orderLineId]: event.target.value }))}
              error={errors.quantity[line.orderLineId]}
            />
          );
        })}
      </fieldset>
      {(errors.lines ?? api.lines) && (
        <p className="ui-field__error" role="alert">
          {errors.lines ?? api.lines}
        </p>
      )}
      {changed && <Message tone="warning">{t('sales:invoices.changed')}</Message>}
      <SaveBar save={save}>
        <Button type="submit" variant="primary" disabled={save.locked || reloading}>
          {t('sales:invoices.issue')}
        </Button>
      </SaveBar>
      {asking && (
        <Dialog
          title={t('sales:invoices.issueTitle', { number: asking.invoiceNo })}
          onClose={() => setAsking(undefined)}
          actions={
            <>
              <Button onClick={() => setAsking(undefined)}>{t('shared:actions.cancel')}</Button>
              <Button variant="primary" disabled={reloading} onClick={issue}>
                {t('sales:invoices.issue')}
              </Button>
            </>
          }
        >
          {t('sales:invoices.issueMessage')}
        </Dialog>
      )}
    </form>
  );
}
