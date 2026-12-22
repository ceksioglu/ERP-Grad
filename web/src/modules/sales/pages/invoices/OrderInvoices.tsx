import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { DataTable, LinkButton, QueryView, Section, StatusBadge, type Column } from '@/shared/ui';
import type { Order } from '../orders/values';
import { useInvoices } from './queries';
import { canInvoice, invoiceTone, type InvoiceSummary } from './values';

/** A confirmed order's invoices, with what's still due on each. A new one covers what has shipped. */
export function OrderInvoices({ order }: { order: Order }) {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Sales');
  const invoices = useInvoices(order.orderId);

  const amount = (key: string, header: string, value: (row: InvoiceSummary) => number): Column<InvoiceSummary> => ({
    key,
    header,
    align: 'end',
    cell: (row) => format.money(value(row), row.currencyCode),
  });
  const columns: Column<InvoiceSummary>[] = [
    {
      key: 'number',
      header: t('sales:invoices.number'),
      nowrap: true,
      cell: (row) => <Link to={`invoices/${row.invoiceId}`}>{row.invoiceNo}</Link>,
    },
    { key: 'issued', header: t('sales:invoices.issuedOn'), nowrap: true, cell: (row) => format.date(row.issuedOn) },
    { key: 'due', header: t('sales:invoices.dueOn'), nowrap: true, cell: (row) => format.date(row.dueOn) },
    amount('total', t('sales:invoices.total'), (row) => row.totalAmount),
    amount('paid', t('sales:invoices.paid'), (row) => row.paidAmount),
    amount('balance', t('sales:invoices.balance'), (row) => row.balanceDue),
    {
      key: 'status',
      header: t('sales:invoices.status'),
      nowrap: true,
      cell: (row) => <StatusBadge label={row.statusLabel} tone={invoiceTone(row)} />,
    },
  ];

  return (
    <Section
      title={t('sales:invoices.title')}
      description={order.status === 'CONFIRMED' && t('sales:invoices.description')}
      actions={
        canWrite &&
        canInvoice(order) && (
          <LinkButton variant="primary" to="invoices/new">
            {t('sales:invoices.new')}
          </LinkButton>
        )
      }
    >
      <QueryView query={invoices}>
        {(rows) =>
          rows.length === 0 ? (
            <p className="ui-state">{t('sales:invoices.empty')}</p>
          ) : (
            <DataTable
              caption={t('sales:invoices.title')}
              columns={columns}
              rows={rows}
              rowKey={(row) => row.invoiceId}
            />
          )
        }
      </QueryView>
    </Section>
  );
}
