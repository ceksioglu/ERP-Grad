import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import { DataTable, LinkButton, PageHeader, Pager, QueryView, StatusBadge, type Column } from '@/shared/ui';
import { CustomerName } from './names';
import { useOrders } from './queries';
import { statusTone, type OrderSummary } from './values';

/** Customer orders, the last entered first. */
export function OrdersPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Sales');
  const list = useListParams({});
  const orders = useOrders({ page: list.page, pageSize: list.pageSize });

  const columns: Column<OrderSummary>[] = [
    {
      key: 'number',
      nowrap: true,
      header: t('sales:orders.fields.number'),
      cell: (row) => <Link to={String(row.orderId)}>{row.orderNo}</Link>,
    },
    {
      key: 'customer',
      header: t('sales:orders.fields.customer'),
      cell: (row) => <CustomerName id={row.customerId} />,
    },
    {
      key: 'orderedOn',
      nowrap: true,
      header: t('sales:orders.fields.orderedOn'),
      cell: (row) => format.date(row.orderedOn),
    },
    {
      key: 'status',
      header: t('sales:orders.fields.status'),
      cell: (row) => <StatusBadge label={row.statusLabel ?? row.status} tone={statusTone(row.status)} />,
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('sales:orders.title')}
        description={t('sales:orders.description')}
        actions={
          canWrite && (
            <LinkButton to="new" variant="primary">
              {t('sales:orders.new')}
            </LinkButton>
          )
        }
      />
      <QueryView query={orders} isEmpty={(page) => page.total === 0} empty={t('sales:orders.empty')}>
        {(page) => (
          <>
            <DataTable
              caption={t('sales:orders.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.orderId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
