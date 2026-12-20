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
import { useCustomers } from './queries';
import type { Customer } from './values';

/** Customers by number: search by number or name, and retired ones on request. */
export function CustomersPage() {
  const { t } = useTranslation();
  const canWrite = useCan('Write.Sales');
  const list = useListParams({ search: '', includeInactive: 'false' });
  const customers = useCustomers({
    search: list.filters.search || undefined,
    includeInactive: list.filters.includeInactive === 'true',
    page: list.page,
    pageSize: list.pageSize,
  });
  const filtered = list.filters.search !== '' || list.filters.includeInactive === 'true';

  const columns: Column<Customer>[] = [
    {
      key: 'code',
      header: t('core:customers.fields.code'),
      nowrap: true,
      cell: (row) => <Link to={String(row.customerId)}>{row.customerCode}</Link>,
    },
    { key: 'name', header: t('core:customers.fields.name'), cell: (row) => row.customerName },
    { key: 'type', header: t('core:customers.fields.type'), cell: (row) => row.customerTypeLabel },
    { key: 'taxNumber', header: t('core:taxNumber.label'), nowrap: true, cell: (row) => row.taxNumber },
    { key: 'city', header: t('core:contact.city'), cell: (row) => row.city },
    { key: 'phone', header: t('core:contact.phone'), nowrap: true, cell: (row) => row.phone },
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
        title={t('core:customers.title')}
        description={t('core:customers.description')}
        actions={
          canWrite && (
            <LinkButton to="new" variant="primary">
              {t('core:customers.new')}
            </LinkButton>
          )
        }
      />
      <div className="ui-filters">
        <SearchField
          label={t('core:customers.search')}
          value={list.filters.search}
          onSearch={(search) => list.setFilter('search', search)}
          maxLength={150}
        />
        <CheckboxField
          label={t('core:customers.showRetired')}
          checked={list.filters.includeInactive === 'true'}
          onChange={(event) => list.setFilter('includeInactive', String(event.target.checked))}
        />
      </div>
      <QueryView
        query={customers}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('core:customers.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('core:customers.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.customerId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
