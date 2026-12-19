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
import { useInvoices, useNames, useSuppliers, type InvoiceSummary } from '../../common/queries';
import { idFrom, statusTone } from '../../common/status';

const invoiceStatuses = ['RECEIVED', 'APPROVED', 'DISPUTED', 'CANCELLED'];

/** Supplier invoices, newest first, with what is still due. */
export function InvoicesPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const names = useNames();
  const canWrite = useCan('Write.Purchasing');
  const suppliers = useSuppliers();
  const list = useListParams({ status: '', supplierId: '' });
  const invoices = useInvoices({
    status: list.filters.status || undefined,
    supplierId: idFrom(list.filters.supplierId),
    page: list.page,
    pageSize: list.pageSize,
  });
  const filtered = list.filters.status !== '' || list.filters.supplierId !== '';

  const columns: Column<InvoiceSummary>[] = [
    {
      key: 'no',
      header: t('purchasing:invoices.fields.no'),
      nowrap: true,
      cell: (row) => <Link to={String(row.invoiceId)}>{row.invoiceNo}</Link>,
    },
    { key: 'supplier', header: t('purchasing:fields.supplier'), cell: (row) => names.supplier(row.supplierId) },
    {
      key: 'issuedOn',
      header: t('purchasing:invoices.fields.issuedOn'),
      nowrap: true,
      cell: (row) => format.date(row.issuedOn),
    },
    {
      key: 'dueOn',
      header: t('purchasing:invoices.fields.dueOn'),
      nowrap: true,
      cell: (row) => format.date(row.dueOn),
    },
    {
      key: 'total',
      header: t('purchasing:invoices.fields.total'),
      align: 'end',
      cell: (row) => format.money(row.totalAmount, row.currencyCode),
    },
    {
      key: 'balance',
      header: t('purchasing:invoices.fields.balanceDue'),
      align: 'end',
      cell: (row) => format.money(row.balanceDue, row.currencyCode),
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
        title={t('purchasing:invoices.title')}
        description={t('purchasing:invoices.description')}
        actions={
          canWrite && (
            <LinkButton to="new" variant="primary">
              {t('purchasing:invoices.new')}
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
          options={invoiceStatuses.map((status) => ({
            value: status,
            label: t(`purchasing:invoices.statuses.${status}`),
          }))}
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
        query={invoices}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('purchasing:invoices.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('purchasing:invoices.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.invoiceId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
