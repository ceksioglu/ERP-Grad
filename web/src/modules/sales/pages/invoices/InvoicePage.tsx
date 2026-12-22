import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { useFormat } from '@/shared/format';
import { DataTable, PageHeader, QueryView, Section, StatusBadge, type Column } from '@/shared/ui';
import { CustomerName, ItemName, ItemQuantity } from '../orders/names';
import { useOrder } from '../orders/queries';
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
  const order = useOrder(invoice.orderId).data;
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
      />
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
      <Section title={t('sales:invoices.lines')}>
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
          <dt>{t('sales:invoices.paid')}</dt>
          <dd>{money(invoice.paidAmount)}</dd>
          <dt>{t('sales:invoices.balance')}</dt>
          <dd>
            <strong>{money(invoice.balanceDue)}</strong>
          </dd>
        </dl>
      </Section>
      <InvoicePayments invoice={invoice} order={order} reloading={reloading} />
    </div>
  );
}
