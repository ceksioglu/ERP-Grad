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
import { usePlans } from './queries';
import { planStatuses, statusTone, type PlanStatus, type PlanSummary } from './values';

/** Production plans, the latest period first, filtered by status. */
export function PlansPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Manufacturing');
  const list = useListParams({ status: '' });
  const status = planStatuses.find((value) => value === list.filters.status);
  const plans = usePlans({ status, page: list.page, pageSize: list.pageSize });

  const columns: Column<PlanSummary>[] = [
    {
      key: 'number',
      nowrap: true,
      header: t('manufacturing:plans.fields.number'),
      cell: (row) => <Link to={String(row.planId)}>{row.planNo}</Link>,
    },
    { key: 'name', header: t('manufacturing:plans.fields.name'), cell: (row) => row.planName },
    {
      key: 'period',
      nowrap: true,
      header: t('manufacturing:plans.fields.period'),
      cell: (row) => `${format.date(row.periodStart)} – ${format.date(row.periodEnd)}`,
    },
    {
      key: 'status',
      header: t('manufacturing:plans.fields.status'),
      cell: (row) => <StatusBadge label={row.statusLabel} tone={statusTone(row.status)} />,
    },
    {
      key: 'lines',
      header: t('manufacturing:plans.fields.lineCount'),
      align: 'end',
      cell: (row) => format.quantity(row.lineCount),
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('manufacturing:plans.title')}
        description={t('manufacturing:plans.description')}
        actions={
          canWrite && (
            <LinkButton to="new" variant="primary">
              {t('manufacturing:plans.new')}
            </LinkButton>
          )
        }
      />
      <div className="ui-filters">
        <SelectField
          label={t('manufacturing:plans.fields.status')}
          value={status ?? ''}
          onChange={(event) => list.setFilter('status', event.target.value)}
          placeholder={t('manufacturing:plans.allStatuses')}
          options={planStatuses.map((value: PlanStatus) => ({
            value,
            label: t(`manufacturing:plans.status.${value}`),
          }))}
        />
      </div>
      <QueryView
        query={plans}
        isEmpty={(page) => page.total === 0}
        empty={status ? t('shared:states.emptyFiltered') : t('manufacturing:plans.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('manufacturing:plans.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.planId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
