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
  StatusBadge,
  type Column,
} from '@/shared/ui';
import { useLocations } from './queries';
import type { Location } from './values';

/** Stock locations by code, with their type, and retired ones on request. */
export function LocationsPage() {
  const { t } = useTranslation();
  const canWrite = useCan('Admin');
  const list = useListParams({ includeInactive: 'false' });
  const locations = useLocations({
    includeInactive: list.filters.includeInactive === 'true',
    page: list.page,
    pageSize: list.pageSize,
  });
  const filtered = list.filters.includeInactive === 'true';

  const columns: Column<Location>[] = [
    {
      key: 'code',
      header: t('core:locations.fields.code'),
      nowrap: true,
      cell: (row) => <Link to={String(row.locationId)}>{row.locationCode}</Link>,
    },
    { key: 'name', header: t('core:locations.fields.name'), cell: (row) => row.locationName },
    { key: 'type', header: t('core:locations.fields.type'), cell: (row) => row.locationTypeLabel },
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
        title={t('core:locations.title')}
        description={t('core:locations.description')}
        actions={
          canWrite && (
            <LinkButton to="new" variant="primary">
              {t('core:locations.new')}
            </LinkButton>
          )
        }
      />
      <div className="ui-filters">
        <CheckboxField
          label={t('core:locations.showRetired')}
          checked={list.filters.includeInactive === 'true'}
          onChange={(event) => list.setFilter('includeInactive', String(event.target.checked))}
        />
      </div>
      <QueryView
        query={locations}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('core:locations.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('core:locations.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.locationId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
