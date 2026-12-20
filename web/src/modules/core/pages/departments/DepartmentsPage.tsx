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
import { useDepartmentList } from './queries';
import type { Department } from './values';

/** Departments by code, each with the department it belongs to, and retired ones on request. */
export function DepartmentsPage() {
  const { t } = useTranslation();
  const canWrite = useCan('Admin');
  const list = useListParams({ includeInactive: 'false' });
  const departments = useDepartmentList({
    includeInactive: list.filters.includeInactive === 'true',
    page: list.page,
    pageSize: list.pageSize,
  });
  const filtered = list.filters.includeInactive === 'true';

  const columns: Column<Department>[] = [
    {
      key: 'code',
      header: t('core:departments.fields.code'),
      nowrap: true,
      cell: (row) => <Link to={String(row.departmentId)}>{row.departmentCode}</Link>,
    },
    { key: 'name', header: t('core:departments.fields.name'), cell: (row) => row.departmentName },
    {
      key: 'parent',
      header: t('core:departments.fields.parent'),
      nowrap: true,
      cell: (row) =>
        row.parentDepartmentId == null ? (
          ''
        ) : (
          <Link to={String(row.parentDepartmentId)}>{row.parentDepartmentCode}</Link>
        ),
    },
    { key: 'location', header: t('core:departments.fields.location'), cell: (row) => row.location },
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
        title={t('core:departments.title')}
        description={t('core:departments.description')}
        actions={
          canWrite && (
            <LinkButton to="new" variant="primary">
              {t('core:departments.new')}
            </LinkButton>
          )
        }
      />
      <div className="ui-filters">
        <CheckboxField
          label={t('core:departments.showRetired')}
          checked={list.filters.includeInactive === 'true'}
          onChange={(event) => list.setFilter('includeInactive', String(event.target.checked))}
        />
      </div>
      <QueryView
        query={departments}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('core:departments.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('core:departments.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.departmentId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
