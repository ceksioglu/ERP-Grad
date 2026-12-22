import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import {
  DataTable,
  DateField,
  LinkButton,
  PageHeader,
  Pager,
  QueryView,
  SelectField,
  StatusBadge,
  type Column,
} from '@/shared/ui';
import { useManufacturableItems } from '../plans/queries';
import { useBoms } from './queries';
import { revisionName, revisionStatuses, revisionTone, useInEffect, type BomSummary } from './values';

/**
 * Bills of materials by item and revision, filtered by item, status and the day they're in effect: "approved, in
 * effect on" a day gives the one production would use then.
 */
export function BomsPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const inEffect = useInEffect();
  const canWrite = useCan('Write.Manufacturing');
  const list = useListParams({ itemId: '', status: '', effectiveOn: '' });
  const itemId = Number(list.filters.itemId) > 0 ? Number(list.filters.itemId) : undefined;
  const status = revisionStatuses.find((value) => value === list.filters.status);
  const effectiveOn = /^\d{4}-\d{2}-\d{2}$/.test(list.filters.effectiveOn) ? list.filters.effectiveOn : undefined;
  const boms = useBoms({ itemId, status, effectiveOn, page: list.page, pageSize: list.pageSize });
  const items = useManufacturableItems();
  const unitOf = (id: number) => items.data?.items.find((item) => item.itemId === id)?.unitLabel;

  const columns: Column<BomSummary>[] = [
    {
      key: 'bom',
      nowrap: true,
      header: t('manufacturing:boms.fields.bom'),
      cell: (row) => <Link to={String(row.bomId)}>{revisionName(row)}</Link>,
    },
    { key: 'item', header: t('manufacturing:boms.fields.item'), cell: (row) => row.itemName },
    {
      key: 'status',
      header: t('manufacturing:boms.fields.status'),
      cell: (row) => <StatusBadge label={row.statusLabel} tone={revisionTone(row.status)} />,
    },
    {
      key: 'effective',
      nowrap: true,
      header: t('manufacturing:boms.fields.inEffect'),
      cell: (row) => inEffect(row.effectiveFrom, row.effectiveTo),
    },
    {
      key: 'base',
      header: t('manufacturing:boms.fields.baseQuantity'),
      align: 'end',
      cell: (row) => format.quantity(row.baseQuantity, unitOf(row.itemId)),
    },
    {
      key: 'lines',
      header: t('manufacturing:boms.fields.lineCount'),
      align: 'end',
      cell: (row) => format.quantity(row.lineCount),
    },
  ];

  const filtered = itemId !== undefined || status !== undefined || effectiveOn !== undefined;
  return (
    <div className="ui-stack">
      <PageHeader
        title={t('manufacturing:boms.title')}
        description={t('manufacturing:boms.description')}
        actions={
          canWrite && (
            <LinkButton to={itemId ? `new?itemId=${itemId}` : 'new'} variant="primary">
              {t('manufacturing:boms.new')}
            </LinkButton>
          )
        }
      />
      <div className="ui-filters">
        <SelectField
          label={t('manufacturing:boms.fields.item')}
          value={list.filters.itemId}
          onChange={(event) => list.setFilter('itemId', event.target.value)}
          placeholder={t('manufacturing:boms.allItems')}
          options={(items.data?.items ?? []).map((item) => ({
            value: String(item.itemId),
            label: `${item.itemCode} – ${item.itemName}`,
          }))}
        />
        <SelectField
          label={t('manufacturing:boms.fields.status')}
          value={status ?? ''}
          onChange={(event) => list.setFilter('status', event.target.value)}
          placeholder={t('manufacturing:boms.allStatuses')}
          options={revisionStatuses.map((value) => ({ value, label: t(`manufacturing:boms.status.${value}`) }))}
        />
        <DateField
          label={t('manufacturing:boms.fields.effectiveOn')}
          value={effectiveOn ?? ''}
          onChange={(event) => list.setFilter('effectiveOn', event.target.value)}
          optional
        />
      </div>
      <QueryView
        query={boms}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('manufacturing:boms.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('manufacturing:boms.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.bomId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
