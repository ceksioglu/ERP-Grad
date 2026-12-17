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
  SelectField,
  StatusBadge,
  type Column,
} from '@/shared/ui';
import { useDepartments, useWorkCenters } from './queries';
import type { WorkCenter } from './values';

/**
 * The example list (docs/frontend-guide.md): filters kept in the address, paging by the API, the three states, and
 * the "New" button only for those who can write.
 */
export function WorkCentersPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Manufacturing');
  const list = useListParams({ departmentId: '', includeInactive: 'false' });
  const departments = useDepartments();
  const workCenters = useWorkCenters({
    departmentId: list.filters.departmentId ? Number(list.filters.departmentId) : undefined,
    includeInactive: list.filters.includeInactive === 'true',
    page: list.page,
    pageSize: list.pageSize,
  });
  const filtered = list.filters.departmentId !== '' || list.filters.includeInactive === 'true';

  const columns: Column<WorkCenter>[] = [
    {
      key: 'code',
      header: t('manufacturing:workCenters.fields.code'),
      cell: (row) => <Link to={String(row.workCenterId)}>{row.workCenterCode}</Link>,
    },
    { key: 'name', header: t('manufacturing:workCenters.fields.name'), cell: (row) => row.workCenterName },
    {
      key: 'department',
      header: t('manufacturing:workCenters.fields.department'),
      cell: (row) => `${row.departmentCode} – ${row.departmentName}`,
    },
    {
      key: 'capacity',
      header: t('manufacturing:workCenters.fields.capacity'),
      align: 'end',
      cell: (row) => format.quantity(row.capacityHoursPerDay),
    },
    {
      key: 'rate',
      header: t('manufacturing:workCenters.fields.hourlyRate'),
      align: 'end',
      cell: (row) => format.money(row.hourlyRate),
    },
    {
      key: 'status',
      header: t('manufacturing:workCenters.fields.status'),
      cell: (row) => (
        <StatusBadge label={t(`shared:active.${row.isActive}`)} tone={row.isActive ? 'success' : 'neutral'} />
      ),
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('manufacturing:workCenters.title')}
        description={t('manufacturing:workCenters.description')}
        actions={
          canWrite && (
            <LinkButton to="new" variant="primary">
              {t('manufacturing:workCenters.new')}
            </LinkButton>
          )
        }
      />
      <div className="ui-filters">
        <SelectField
          label={t('manufacturing:workCenters.fields.department')}
          value={list.filters.departmentId}
          onChange={(event) => list.setFilter('departmentId', event.target.value)}
          placeholder={t('manufacturing:workCenters.allDepartments')}
          options={(departments.data?.items ?? []).map((department) => ({
            value: String(department.departmentId),
            label: `${department.departmentCode} – ${department.departmentName}`,
          }))}
        />
        <CheckboxField
          label={t('manufacturing:workCenters.showRetired')}
          checked={list.filters.includeInactive === 'true'}
          onChange={(event) => list.setFilter('includeInactive', String(event.target.checked))}
        />
      </div>
      <QueryView
        query={workCenters}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('manufacturing:workCenters.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('manufacturing:workCenters.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.workCenterId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
