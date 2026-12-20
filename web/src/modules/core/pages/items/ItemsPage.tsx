import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import {
  CheckboxField,
  DataTable,
  LinkButton,
  PageHeader,
  Pager,
  QueryView,
  SearchField,
  SelectField,
  StatusBadge,
  type Column,
} from '@/shared/ui';
import { useCategories, useItems } from './queries';
import { itemRoles, type Item } from './values';

/** Items by code: search by code or name, filter by category, and retired ones on request. */
export function ItemsPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Admin');
  const list = useListParams({ search: '', categoryCode: '', includeInactive: 'false' });
  const categories = useCategories();
  const items = useItems({
    search: list.filters.search || undefined,
    categoryCode: list.filters.categoryCode || undefined,
    includeInactive: list.filters.includeInactive === 'true',
    page: list.page,
    pageSize: list.pageSize,
  });
  const filtered =
    list.filters.search !== '' || list.filters.categoryCode !== '' || list.filters.includeInactive === 'true';

  const columns: Column<Item>[] = [
    {
      key: 'code',
      header: t('core:items.fields.code'),
      nowrap: true,
      cell: (row) => <Link to={String(row.itemId)}>{row.itemCode}</Link>,
    },
    { key: 'name', header: t('core:items.fields.name'), cell: (row) => row.itemName },
    { key: 'category', header: t('core:items.fields.category'), cell: (row) => row.categoryLabel },
    { key: 'unit', header: t('core:items.fields.unit'), cell: (row) => row.unitLabel },
    {
      key: 'roles',
      header: t('core:items.fields.roles'),
      cell: (row) =>
        itemRoles
          .filter((role) => row[role])
          .map((role) => t(`core:items.rolesShort.${role}`))
          .join(', '),
    },
    {
      key: 'price',
      header: t('core:items.fields.listPrice'),
      align: 'end',
      cell: (row) => format.money(row.listPrice),
    },
    {
      key: 'status',
      header: t('core:items.fields.status'),
      cell: (row) => (
        <StatusBadge label={t(`shared:active.${row.isActive}`)} tone={row.isActive ? 'success' : 'neutral'} />
      ),
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('core:items.title')}
        description={t('core:items.description')}
        actions={
          canWrite && (
            <LinkButton to="new" variant="primary">
              {t('core:items.new')}
            </LinkButton>
          )
        }
      />
      <div className="ui-filters">
        <SearchField
          label={t('core:items.search')}
          value={list.filters.search}
          onSearch={(search) => list.setFilter('search', search)}
          maxLength={150}
        />
        <SelectField
          label={t('core:items.fields.category')}
          value={list.filters.categoryCode}
          onChange={(event) => list.setFilter('categoryCode', event.target.value)}
          placeholder={t('core:items.allCategories')}
          options={(categories.data ?? []).map((category) => ({
            value: category.categoryCode,
            label: category.categoryLabel,
          }))}
        />
        <CheckboxField
          label={t('core:items.showRetired')}
          checked={list.filters.includeInactive === 'true'}
          onChange={(event) => list.setFilter('includeInactive', String(event.target.checked))}
        />
      </div>
      <QueryView
        query={items}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('core:items.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('core:items.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.itemId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
