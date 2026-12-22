import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import { DataTable, LinkButton, PageHeader, Pager, QueryView, SelectField, type Column } from '@/shared/ui';
import { useNames, useOrders, useReceipts, type ReceiptSummary } from '../../common/queries';
import { idFrom } from '../../common/status';

/** Goods received from suppliers, newest first, optionally for one order. */
export function ReceiptsPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const names = useNames();
  const canWrite = useCan('Write.Purchasing');
  const list = useListParams({ orderId: '' });
  const orders = useOrders({ page: 1, pageSize: 200 });
  const receipts = useReceipts({ orderId: idFrom(list.filters.orderId), page: list.page, pageSize: list.pageSize });

  const columns: Column<ReceiptSummary>[] = [
    {
      key: 'no',
      header: t('purchasing:receipts.fields.no'),
      nowrap: true,
      cell: (row) => <Link to={String(row.receiptId)}>{row.receiptNo}</Link>,
    },
    { key: 'id', header: t('purchasing:receipts.fields.id'), align: 'end', cell: (row) => row.receiptId },
    {
      key: 'order',
      header: t('purchasing:orders.fields.no'),
      nowrap: true,
      cell: (row) => <Link to={`/purchasing/orders/${row.orderId}`}>{row.orderNo}</Link>,
    },
    { key: 'note', header: t('purchasing:receipts.fields.deliveryNoteNo'), cell: (row) => row.deliveryNoteNo },
    {
      key: 'location',
      header: t('purchasing:receipts.fields.location'),
      cell: (row) => names.location(row.locationId),
    },
    {
      key: 'on',
      header: t('purchasing:receipts.fields.receivedOn'),
      nowrap: true,
      cell: (row) => format.date(row.receivedOn),
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('purchasing:receipts.title')}
        description={t('purchasing:receipts.description')}
        actions={
          canWrite && (
            <LinkButton to="new" variant="primary">
              {t('purchasing:receipts.new')}
            </LinkButton>
          )
        }
      />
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
        query={receipts}
        isEmpty={(page) => page.total === 0}
        empty={list.filters.orderId ? t('shared:states.emptyFiltered') : t('purchasing:receipts.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('purchasing:receipts.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.receiptId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
