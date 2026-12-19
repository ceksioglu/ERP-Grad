import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import {
  DataTable,
  LinkButton,
  PageHeader,
  Pager,
  QueryView,
  SelectField,
  StatusBadge,
  type Column,
} from '@/shared/ui';
import { useOrders, useSuppliers, type OrderSummary } from '../../common/queries';
import { idFrom, statusTone } from '../../common/status';

const orderStatuses = ['DRAFT', 'APPROVED', 'SENT', 'CLOSED', 'CANCELLED'];

/** Purchase orders to suppliers, newest first. */
export function OrdersPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Purchasing');
  const suppliers = useSuppliers();
  const list = useListParams({ status: '', supplierId: '' });
  const orders = useOrders({
    status: list.filters.status || undefined,
    supplierId: idFrom(list.filters.supplierId),
    page: list.page,
    pageSize: list.pageSize,
  });
  const filtered = list.filters.status !== '' || list.filters.supplierId !== '';

  const columns: Column<OrderSummary>[] = [
    {
      key: 'no',
      header: t('purchasing:orders.fields.no'),
      nowrap: true,
      cell: (row) => <Link to={String(row.orderId)}>{row.orderNo}</Link>,
    },
    { key: 'supplier', header: t('purchasing:fields.supplier'), cell: (row) => row.supplierName },
    {
      key: 'orderedOn',
      header: t('purchasing:orders.fields.orderedOn'),
      nowrap: true,
      cell: (row) => format.date(row.orderedOn),
    },
    {
      key: 'expectedOn',
      header: t('purchasing:orders.fields.expectedOn'),
      nowrap: true,
      cell: (row) => format.date(row.expectedOn),
    },
    {
      key: 'status',
      header: t('purchasing:fields.status'),
      cell: (row) => <StatusBadge label={row.statusLabel ?? row.status} tone={statusTone(row.status)} />,
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('purchasing:orders.title')}
        description={t('purchasing:orders.description')}
        actions={
          canWrite && (
            <LinkButton to="new" variant="primary">
              {t('purchasing:orders.new')}
            </LinkButton>
          )
        }
      />
      <div className="ui-filters">
        <SelectField
          label={t('purchasing:fields.status')}
          value={list.filters.status}
          onChange={(event) => list.setFilter('status', event.target.value)}
          placeholder={t('purchasing:fields.allStatuses')}
          options={orderStatuses.map((status) => ({ value: status, label: t(`purchasing:orders.statuses.${status}`) }))}
        />
        <SelectField
          label={t('purchasing:fields.supplier')}
          value={list.filters.supplierId}
          onChange={(event) => list.setFilter('supplierId', event.target.value)}
          placeholder={t('purchasing:fields.allSuppliers')}
          options={(suppliers.data?.items ?? []).map((supplier) => ({
            value: String(supplier.supplierId),
            label: supplier.supplierName,
          }))}
        />
      </div>
      <QueryView
        query={orders}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('purchasing:orders.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('purchasing:orders.title')}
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
