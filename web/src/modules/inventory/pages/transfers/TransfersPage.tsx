import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import { DataTable, LinkButton, PageHeader, Pager, QueryView, StatusBadge, type Column } from '@/shared/ui';
import { ItemFilter, LocationFilter } from '../stock/Filters';
import { useAllItems } from '../stock/queries';
import { idFilter } from '../stock/values';
import { useTransfers } from './queries';
import { transferTone, unitsOf, type Transfer } from './values';

/** Stock moved between locations, the newest first, for one item or one location (leaving or arriving). */
export function TransfersPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Inventory');
  const list = useListParams({ itemId: '', locationId: '' });
  const units = unitsOf(useAllItems().data?.items);
  const transfers = useTransfers({
    itemId: idFilter(list.filters.itemId),
    locationId: idFilter(list.filters.locationId),
    page: list.page,
    pageSize: list.pageSize,
  });
  const filtered = Object.values(list.filters).some((value) => value !== '');

  const columns: Column<Transfer>[] = [
    {
      key: 'id',
      header: t('inventory:transfers.id'),
      nowrap: true,
      cell: (row) => <Link to={String(row.transferId)}>#{row.transferId}</Link>,
    },
    { key: 'date', header: t('inventory:fields.date'), nowrap: true, cell: (row) => format.date(row.movedOn) },
    { key: 'item', header: t('inventory:fields.item'), cell: (row) => `${row.itemCode} – ${row.itemName}` },
    {
      key: 'quantity',
      header: t('inventory:fields.quantity'),
      align: 'end',
      nowrap: true,
      cell: (row) => format.quantity(row.quantity, units.get(row.itemId)),
    },
    { key: 'from', header: t('inventory:transfers.from'), nowrap: true, cell: (row) => row.fromLocationCode },
    { key: 'to', header: t('inventory:transfers.to'), nowrap: true, cell: (row) => row.toLocationCode },
    {
      key: 'status',
      header: t('inventory:transfers.status'),
      nowrap: true,
      cell: (row) => (
        <StatusBadge label={t(`inventory:transfers.reversed.${row.reversed}`)} tone={transferTone(row.reversed)} />
      ),
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('inventory:transfers.title')}
        description={t('inventory:transfers.description')}
        actions={
          canWrite && (
            <LinkButton to="new" variant="primary">
              {t('inventory:transfers.new')}
            </LinkButton>
          )
        }
      />
      <div className="ui-filters">
        <ItemFilter value={list.filters.itemId} onChange={(value) => list.setFilter('itemId', value)} />
        <LocationFilter value={list.filters.locationId} onChange={(value) => list.setFilter('locationId', value)} />
      </div>
      <QueryView
        query={transfers}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('inventory:transfers.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('inventory:transfers.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.transferId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
