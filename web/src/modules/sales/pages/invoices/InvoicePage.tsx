import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { useFormat } from '@/shared/format';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import {
  ConfirmButton,
  DataTable,
  LinkButton,
  PageHeader,
  QueryView,
  SaveBar,
  Section,
  StatusBadge,
  type Column,
} from '@/shared/ui';
import { CustomerName, ItemName, ItemQuantity } from '../orders/names';
import { orderKeys, useOrder } from '../orders/queries';
import { CreditNotes } from '../returns/CreditNotes';
import { canReturn } from '../returns/values';
import { InvoicePayments } from './InvoicePayments';
import { useInvoice } from './queries';
import { invoiceTone, type Invoice } from './values';

type Line = Invoice['lines'][number];

/** One invoice, as it was issued, with what has been paid on it. It can't be changed. */
export function InvoicePage() {
  const params = useParams();
  const orderId = Number(params.id);
  const invoice = useInvoice(orderId, Number(params.invoiceId));
  return (
    <QueryView query={invoice}>
      {(details) => <InvoiceDetails invoice={details} reloading={invoice.fetchStatus !== 'idle'} />}
    </QueryView>
  );
}

function InvoiceDetails({ invoice, reloading }: { invoice: Invoice; reloading: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Sales');
  const order = useOrder(invoice.orderId).data;
  const path = { orderId: invoice.orderId, invoiceId: invoice.invoiceId };
  const cancellation = useSave({
    id: `sales.invoice.${invoice.invoiceId}.cancel`,
    refresh: [orderKeys.one(invoice.orderId), orderKeys.lists(), ['sales', 'weekly-report']],
  });
  const cancellable =
    invoice.status === 'ISSUED' &&
    invoice.creditedAmount === invoice.totalAmount &&
    invoice.paidAmount === 0 &&
    invoice.refundedAmount === 0 &&
    invoice.lines.every((row) => row.returnedQuantity === 0);
  const money = (value: number) => format.money(value, invoice.currencyCode);

  const columns: Column<Line>[] = [
    { key: 'no', header: t('sales:orders.lines.no'), align: 'end', cell: (row) => row.lineNo },
    { key: 'item', header: t('sales:orders.lines.item'), cell: (row) => <ItemName id={row.itemId} /> },
    {
      key: 'quantity',
      header: t('sales:orders.lines.quantity'),
      align: 'end',
      cell: (row) => <ItemQuantity itemId={row.itemId} value={row.quantity} />,
    },
    ...(invoice.lines.some((row) => row.returnedQuantity > 0)
      ? [
          {
            key: 'returned',
            header: t('sales:returns.returned'),
            align: 'end' as const,
            cell: (row: Line) => <ItemQuantity itemId={row.itemId} value={row.returnedQuantity} />,
          },
        ]
      : []),
    {
      key: 'price',
      header: t('sales:orders.lines.unitPrice'),
      align: 'end',
      cell: (row) => money(row.unitPrice),
    },
    {
      key: 'rate',
      header: t('sales:orders.lines.taxRate'),
      align: 'end',
      cell: (row) => t('sales:orders.lines.taxValue', { rate: format.quantity(row.taxRate) }),
    },
    { key: 'subtotal', header: t('sales:invoices.subtotal'), align: 'end', cell: (row) => money(row.subtotalAmount) },
    { key: 'tax', header: t('sales:invoices.tax'), align: 'end', cell: (row) => money(row.taxAmount) },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={invoice.invoiceNo}
        description={<StatusBadge label={invoice.statusLabel} tone={invoiceTone(invoice)} />}
        back=".."
        actions={
          canWrite &&
          cancellable && (
            <ConfirmButton
              title={t('sales:invoices.cancelTitle', { number: invoice.invoiceNo })}
              message={t('sales:invoices.cancelDescription')}
              disabled={reloading || cancellation.locked}
              onConfirm={() =>
                void cancellation.save(
                  saveRequest('post', '/api/sales-orders/{orderId}/invoices/{invoiceId}/cancel', { params: { path } }),
                )
              }
            >
              {t('sales:invoices.cancel')}
            </ConfirmButton>
          )
        }
      />
      {canWrite && cancellation.status !== 'idle' && <SaveBar save={cancellation} />}
      <dl className="ui-card ui-details">
        <dt>{t('sales:invoices.order')}</dt>
        <dd>
          <Link to="..">{order?.orderNo ?? `#${invoice.orderId}`}</Link>
        </dd>
        <dt>{t('sales:orders.fields.customer')}</dt>
        <dd>{order && <CustomerName id={order.customerId} />}</dd>
        <dt>{t('sales:invoices.issuedOn')}</dt>
        <dd>{format.date(invoice.issuedOn)}</dd>
        <dt>{t('sales:invoices.dueOn')}</dt>
        <dd>{format.date(invoice.dueOn)}</dd>
      </dl>
      <Section
        title={t('sales:invoices.lines')}
        actions={canWrite && canReturn(invoice) && <LinkButton to="return">{t('sales:returns.new')}</LinkButton>}
      >
        <DataTable
          caption={t('sales:invoices.lines')}
          columns={columns}
          rows={invoice.lines}
          rowKey={(row) => row.lineNo}
        />
        <dl className="ui-details">
          <dt>{t('sales:invoices.subtotal')}</dt>
          <dd>{money(invoice.subtotalAmount)}</dd>
          <dt>{t('sales:invoices.tax')}</dt>
          <dd>{money(invoice.taxAmount)}</dd>
          <dt>{t('sales:invoices.total')}</dt>
          <dd>{money(invoice.totalAmount)}</dd>
          {invoice.creditedAmount > 0 && (
            <>
              <dt>{t('sales:invoices.credited')}</dt>
              <dd>{money(invoice.creditedAmount)}</dd>
            </>
          )}
          <dt>{t('sales:invoices.paid')}</dt>
          <dd>{money(invoice.paidAmount)}</dd>
          {invoice.refundedAmount > 0 && (
            <>
              <dt>{t('sales:invoices.refunded')}</dt>
              <dd>{money(invoice.refundedAmount)}</dd>
            </>
          )}
          <dt>{t('sales:invoices.balance')}</dt>
          <dd>
            <strong>{money(invoice.balanceDue)}</strong>
          </dd>
        </dl>
      </Section>
      <CreditNotes invoice={invoice} order={order} reloading={reloading} />
      <InvoicePayments key={invoice.invoiceId} invoice={invoice} order={order} reloading={reloading} />
    </div>
  );
}
