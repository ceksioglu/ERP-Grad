import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useCan } from '@/shared/api/session';
import { useListParams } from '@/shared/list-params';
import {
  CheckboxField,
  DataTable,
  LinkButton,
  PageHeader,
  Pager,
  QueryView,
  SearchField,
  StatusBadge,
  type Column,
} from '@/shared/ui';
import { useSuppliers } from './queries';
import type { Supplier } from './values';

/** Suppliers by number: search by number or name, and retired ones on request. */
export function SuppliersPage() {
  const { t } = useTranslation();
  const canWrite = useCan('Write.Purchasing');
  const list = useListParams({ search: '', includeInactive: 'false' });
  const suppliers = useSuppliers({
    search: list.filters.search || undefined,
    includeInactive: list.filters.includeInactive === 'true',
    page: list.page,
    pageSize: list.pageSize,
  });
  const filtered = list.filters.search !== '' || list.filters.includeInactive === 'true';

  const columns: Column<Supplier>[] = [
    {
      key: 'code',
      header: t('core:suppliers.fields.code'),
      nowrap: true,
      cell: (row) => <Link to={String(row.supplierId)}>{row.supplierCode}</Link>,
    },
    { key: 'name', header: t('core:suppliers.fields.name'), cell: (row) => row.supplierName },
    { key: 'taxNumber', header: t('core:taxNumber.label'), nowrap: true, cell: (row) => row.taxNumber },
    { key: 'city', header: t('core:contact.city'), cell: (row) => row.city },
    { key: 'phone', header: t('core:contact.phone'), nowrap: true, cell: (row) => row.phone },
    {
      key: 'terms',
      header: t('core:suppliers.fields.paymentTermsDays'),
      align: 'end',
      cell: (row) => (row.paymentTermsDays == null ? '' : String(row.paymentTermsDays)),
    },
    {
      key: 'status',
      header: t('core:status'),
      cell: (row) => (
        <StatusBadge label={t(`shared:active.${row.isActive}`)} tone={row.isActive ? 'success' : 'neutral'} />
      ),
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('core:suppliers.title')}
        description={t('core:suppliers.description')}
        actions={
          canWrite && (
            <LinkButton to="new" variant="primary">
              {t('core:suppliers.new')}
            </LinkButton>
          )
        }
      />
      <div className="ui-filters">
        <SearchField
          label={t('core:suppliers.search')}
          value={list.filters.search}
          onSearch={(search) => list.setFilter('search', search)}
          maxLength={150}
        />
        <CheckboxField
          label={t('core:suppliers.showRetired')}
          checked={list.filters.includeInactive === 'true'}
          onChange={(event) => list.setFilter('includeInactive', String(event.target.checked))}
        />
      </div>
      <QueryView
        query={suppliers}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('core:suppliers.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('core:suppliers.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.supplierId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
