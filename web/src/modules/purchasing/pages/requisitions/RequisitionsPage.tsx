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
import { useNames, useRequisitions, type RequisitionSummary } from '../../common/queries';
import { statusTone } from '../../common/status';

const requisitionStatuses = ['DRAFT', 'SUBMITTED', 'APPROVED', 'REJECTED', 'CLOSED', 'CANCELLED'];

/** What departments need bought, newest first. */
export function RequisitionsPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const names = useNames();
  const canWrite = useCan('Write.Purchasing');
  const list = useListParams({ status: '' });
  const requisitions = useRequisitions({
    status: list.filters.status || undefined,
    page: list.page,
    pageSize: list.pageSize,
  });

  const columns: Column<RequisitionSummary>[] = [
    {
      key: 'no',
      header: t('purchasing:requisitions.fields.no'),
      nowrap: true,
      cell: (row) => <Link to={String(row.requisitionId)}>{row.requisitionNo}</Link>,
    },
    {
      key: 'department',
      header: t('purchasing:requisitions.fields.department'),
      cell: (row) => names.department(row.departmentId),
    },
    {
      key: 'requestedOn',
      header: t('purchasing:requisitions.fields.requestedOn'),
      nowrap: true,
      cell: (row) => format.date(row.requestedOn),
    },
    {
      key: 'requiredBy',
      header: t('purchasing:requisitions.fields.requiredBy'),
      nowrap: true,
      cell: (row) => format.date(row.requiredBy),
    },
    { key: 'priority', header: t('purchasing:requisitions.fields.priority'), cell: (row) => row.priorityLabel },
    {
      key: 'status',
      header: t('purchasing:fields.status'),
      cell: (row) => <StatusBadge label={row.statusLabel ?? row.status} tone={statusTone(row.status)} />,
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('purchasing:requisitions.title')}
        description={t('purchasing:requisitions.description')}
        actions={
          canWrite && (
            <LinkButton to="new" variant="primary">
              {t('purchasing:requisitions.new')}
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
          options={requisitionStatuses.map((status) => ({
            value: status,
            label: t(`purchasing:requisitions.statuses.${status}`),
          }))}
        />
      </div>
      <QueryView
        query={requisitions}
        isEmpty={(page) => page.total === 0}
        empty={list.filters.status ? t('shared:states.emptyFiltered') : t('purchasing:requisitions.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('purchasing:requisitions.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.requisitionId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
