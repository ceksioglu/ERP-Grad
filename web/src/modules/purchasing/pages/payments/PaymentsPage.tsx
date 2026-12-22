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
import { useNames, usePayments, useSuppliers, type PaymentSummary } from '../../common/queries';
import { idFrom } from '../../common/status';

/** Money paid to suppliers, refunds from them, and reversals, newest first. */
export function PaymentsPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const names = useNames();
  const canWrite = useCan('Write.Purchasing');
  const suppliers = useSuppliers();
  const list = useListParams({ supplierId: '' });
  const payments = usePayments({
    supplierId: idFrom(list.filters.supplierId),
    page: list.page,
    pageSize: list.pageSize,
  });

  const columns: Column<PaymentSummary>[] = [
    {
      key: 'no',
      header: t('purchasing:payments.fields.no'),
      nowrap: true,
      cell: (row) => <Link to={String(row.paymentId)}>{row.paymentNo}</Link>,
    },
    { key: 'supplier', header: t('purchasing:fields.supplier'), cell: (row) => names.supplier(row.supplierId) },
    {
      key: 'paidOn',
      header: t('purchasing:payments.fields.paidOn'),
      nowrap: true,
      cell: (row) => format.date(row.paidOn),
    },
    {
      key: 'type',
      header: t('purchasing:payments.fields.type'),
      cell: (row) => (
        <StatusBadge
          label={row.paymentTypeLabel ?? row.paymentType}
          tone={row.reversesPaymentId !== null ? 'warning' : row.paymentType === 'REFUND' ? 'info' : 'neutral'}
        />
      ),
    },
    {
      key: 'amount',
      header: t('purchasing:payments.fields.amount'),
      align: 'end',
      cell: (row) => format.money(row.amount, row.currencyCode),
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('purchasing:payments.title')}
        description={t('purchasing:payments.description')}
        actions={
          canWrite && (
            <LinkButton to="new" variant="primary">
              {t('purchasing:payments.new')}
            </LinkButton>
          )
        }
      />
      <div className="ui-filters">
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
        query={payments}
        isEmpty={(page) => page.total === 0}
        empty={list.filters.supplierId ? t('shared:states.emptyFiltered') : t('purchasing:payments.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('purchasing:payments.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.paymentId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
