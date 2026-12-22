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
import { revisionName, revisionStatuses, revisionTone } from '../boms/values';
import { useManufacturableItems } from '../plans/queries';
import { useRoutings } from './queries';
import type { RoutingSummary } from './values';

/** Routings by item and revision, filtered by item and status: "approved" gives the one production uses. */
export function RoutingsPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Manufacturing');
  const list = useListParams({ itemId: '', status: '' });
  const itemId = Number(list.filters.itemId) > 0 ? Number(list.filters.itemId) : undefined;
  const status = revisionStatuses.find((value) => value === list.filters.status);
  const routings = useRoutings({ itemId, status, page: list.page, pageSize: list.pageSize });
  const items = useManufacturableItems();

  const columns: Column<RoutingSummary>[] = [
    {
      key: 'routing',
      nowrap: true,
      header: t('manufacturing:routings.fields.routing'),
      cell: (row) => <Link to={String(row.routingId)}>{revisionName(row)}</Link>,
    },
    { key: 'item', header: t('manufacturing:routings.fields.item'), cell: (row) => row.itemName },
    {
      key: 'status',
      header: t('manufacturing:routings.fields.status'),
      cell: (row) => <StatusBadge label={row.statusLabel} tone={revisionTone(row.status)} />,
    },
    {
      key: 'operations',
      header: t('manufacturing:routings.fields.operationCount'),
      align: 'end',
      cell: (row) => format.quantity(row.operationCount),
    },
  ];

  const filtered = itemId !== undefined || status !== undefined;
  return (
    <div className="ui-stack">
      <PageHeader
        title={t('manufacturing:routings.title')}
        description={t('manufacturing:routings.description')}
        actions={
          canWrite && (
            <LinkButton to={itemId ? `new?itemId=${itemId}` : 'new'} variant="primary">
              {t('manufacturing:routings.new')}
            </LinkButton>
          )
        }
      />
      <div className="ui-filters">
        <SelectField
          label={t('manufacturing:routings.fields.item')}
          value={list.filters.itemId}
          onChange={(event) => list.setFilter('itemId', event.target.value)}
          placeholder={t('manufacturing:boms.allItems')}
          options={(items.data?.items ?? []).map((item) => ({
            value: String(item.itemId),
            label: `${item.itemCode} – ${item.itemName}`,
          }))}
        />
        <SelectField
          label={t('manufacturing:routings.fields.status')}
          value={status ?? ''}
          onChange={(event) => list.setFilter('status', event.target.value)}
          placeholder={t('manufacturing:boms.allStatuses')}
          options={revisionStatuses.map((value) => ({ value, label: t(`manufacturing:boms.status.${value}`) }))}
        />
      </div>
      <QueryView
        query={routings}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('manufacturing:routings.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('manufacturing:routings.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.routingId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
