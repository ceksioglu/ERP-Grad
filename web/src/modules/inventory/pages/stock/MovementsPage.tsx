import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import { DataTable, DateField, PageHeader, Pager, QueryView, SelectField, StatusBadge, type Column } from '@/shared/ui';
import { ItemFilter, LocationFilter } from './Filters';
import { useMovements } from './queries';
import { dayFilter, directionTone, idFilter, movementTypes, signedQuantity, type Movement } from './values';

/** Every stock movement, the newest first, by item, location, type and days (from and to included). */
export function MovementsPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const list = useListParams({ itemId: '', locationId: '', movementType: '', from: '', to: '' });
  const movementType = movementTypes.find((value) => value === list.filters.movementType);
  const movements = useMovements({
    itemId: idFilter(list.filters.itemId),
    locationId: idFilter(list.filters.locationId),
    movementType,
    from: dayFilter(list.filters.from),
    to: dayFilter(list.filters.to),
    page: list.page,
    pageSize: list.pageSize,
  });
  const filtered = Object.values(list.filters).some((value) => value !== '');

  const columns: Column<Movement>[] = [
    {
      key: 'id',
      nowrap: true,
      header: t('inventory:movements.id'),
      cell: (row) => <Link to={String(row.movementId)}>#{row.movementId}</Link>,
    },
    { key: 'date', nowrap: true, header: t('inventory:fields.date'), cell: (row) => format.date(row.movedOn) },
    {
      key: 'type',
      header: t('inventory:fields.type'),
      cell: (row) => <StatusBadge label={row.movementTypeLabel} tone={directionTone(row.direction)} />,
    },
    { key: 'location', nowrap: true, header: t('inventory:fields.location'), cell: (row) => row.locationCode },
    { key: 'item', header: t('inventory:fields.item'), cell: (row) => `${row.itemCode} – ${row.itemName}` },
    {
      key: 'quantity',
      header: t('inventory:fields.quantity'),
      align: 'end',
      nowrap: true,
      cell: (row) => signedQuantity(row, format),
    },
    { key: 'recordedBy', header: t('inventory:fields.recordedBy'), cell: (row) => row.recordedByName },
    {
      key: 'reversal',
      header: t('inventory:movements.reversal'),
      nowrap: true,
      cell: (row) =>
        row.reversedByMovementId != null ? (
          <Link to={String(row.reversedByMovementId)}>
            {t('inventory:movements.reversedBy', { id: row.reversedByMovementId })}
          </Link>
        ) : row.reversesMovementId != null ? (
          <Link to={String(row.reversesMovementId)}>
            {t('inventory:movements.reverses', { id: row.reversesMovementId })}
          </Link>
        ) : (
          ''
        ),
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader title={t('inventory:movements.title')} description={t('inventory:movements.description')} />
      <div className="ui-filters">
        <ItemFilter value={list.filters.itemId} onChange={(value) => list.setFilter('itemId', value)} />
        <LocationFilter value={list.filters.locationId} onChange={(value) => list.setFilter('locationId', value)} />
        <SelectField
          label={t('inventory:fields.type')}
          value={movementType ?? ''}
          onChange={(event) => list.setFilter('movementType', event.target.value)}
          placeholder={t('inventory:movements.allTypes')}
          options={movementTypes.map((value) => ({ value, label: t(`inventory:movements.types.${value}`) }))}
        />
        <DateField
          label={t('inventory:movements.from')}
          optional
          value={list.filters.from}
          onChange={(event) => list.setFilter('from', event.target.value)}
        />
        <DateField
          label={t('inventory:movements.to')}
          optional
          value={list.filters.to}
          onChange={(event) => list.setFilter('to', event.target.value)}
        />
      </div>
      <QueryView
        query={movements}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('inventory:movements.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('inventory:movements.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.movementId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
