import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import { DataTable, PageHeader, Pager, QueryView, SelectField, type Column } from '@/shared/ui';
import { useNames, useOrders, useReturns, type Return } from '../../common/queries';
import { idFrom } from '../../common/status';

/** Accepted goods sent back to suppliers. A new return starts from its goods receipt. */
export function ReturnsPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const names = useNames();
  const list = useListParams({ orderId: '' });
  const orders = useOrders({ page: 1, pageSize: 200 });
  const returns = useReturns({ orderId: idFrom(list.filters.orderId), page: list.page, pageSize: list.pageSize });
  const orderNo = (id: number) => orders.data?.items.find((order) => order.orderId === id)?.orderNo ?? `#${id}`;

  const columns: Column<Return>[] = [
    {
      key: 'id',
      header: t('purchasing:returns.fields.id'),
      nowrap: true,
      cell: (row) => <Link to={String(row.returnId)}>{t('purchasing:returns.one', { id: row.returnId })}</Link>,
    },
    {
      key: 'order',
      header: t('purchasing:orders.fields.no'),
      nowrap: true,
      cell: (row) => <Link to={`/purchasing/orders/${row.orderId}`}>{orderNo(row.orderId)}</Link>,
    },
    {
      key: 'quantity',
      header: t('purchasing:lines.quantity'),
      align: 'end',
      cell: (row) => format.quantity(row.quantity),
    },
    {
      key: 'location',
      header: t('purchasing:receipts.fields.location'),
      cell: (row) => names.location(row.locationId),
    },
    { key: 'reason', header: t('purchasing:returns.fields.reason'), cell: (row) => row.reason },
    {
      key: 'credited',
      header: t('purchasing:returns.fields.creditNote'),
      cell: (row) => (row.creditNoteId ? t('purchasing:returns.credited') : t('purchasing:returns.notCredited')),
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader title={t('purchasing:returns.title')} description={t('purchasing:returns.description')} />
      <div className="ui-filters">
        <SelectField
          label={t('purchasing:fields.order')}
          value={list.filters.orderId}
          onChange={(event) => list.setFilter('orderId', event.target.value)}
          placeholder={t('purchasing:fields.allOrders')}
          options={(orders.data?.items ?? []).map((order) => ({
            value: String(order.orderId),
            label: `${order.orderNo} – ${order.supplierName}`,
          }))}
        />
      </div>
      <QueryView
        query={returns}
        isEmpty={(page) => page.total === 0}
        empty={list.filters.orderId ? t('shared:states.emptyFiltered') : t('purchasing:returns.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('purchasing:returns.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.returnId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
