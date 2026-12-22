import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import {
  CheckboxField,
  DataTable,
  DateField,
  PageHeader,
  Pager,
  QueryView,
  SelectField,
  type Column,
} from '@/shared/ui';
import { ItemFilter, LocationFilter } from './Filters';
import { useAllItems, useAllLocations, useBalances, useCategories } from './queries';
import { dayFilter, idFilter, type Balance } from './values';

/**
 * What each location holds, by location then item: now, or at the end of a past day. Zero balances only on request.
 * Each row opens its movements, and for those who write stock, a count of it (not for serial-numbered items, CORE-11,
 * nor at a retired location, which takes no postings).
 */
export function BalancesPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const list = useListParams({ locationId: '', itemId: '', categoryCode: '', onDate: '', includeZero: 'false' });
  const categories = useCategories();
  const canCount = useCan('Write.Inventory');
  // A Count link shows only for an item and a location that are in these lists and can be counted: a serial-numbered
  // item or a retired location can't.
  const items = useAllItems().data?.items;
  const locations = useAllLocations().data?.items;
  const countable = new Set((items ?? []).filter((item) => !item.isSerialized).map((item) => item.itemId));
  const open = new Set(
    (locations ?? []).filter((location) => location.isActive).map((location) => location.locationId),
  );
  const onDate = dayFilter(list.filters.onDate);
  const balances = useBalances({
    locationId: idFilter(list.filters.locationId),
    itemId: idFilter(list.filters.itemId),
    categoryCode: list.filters.categoryCode || undefined,
    onDate,
    includeZero: list.filters.includeZero === 'true' || undefined,
    page: list.page,
    pageSize: list.pageSize,
  });
  const filtered = Object.entries(list.filters).some(([name, value]) =>
    name === 'includeZero' ? value === 'true' : value !== '',
  );

  const columns: Column<Balance>[] = [
    { key: 'location', nowrap: true, header: t('inventory:fields.location'), cell: (row) => row.locationCode },
    { key: 'item', header: t('inventory:fields.item'), cell: (row) => `${row.itemCode} – ${row.itemName}` },
    {
      key: 'quantity',
      header: onDate ? t('inventory:balances.onHandOn', { date: format.date(onDate) }) : t('inventory:balances.onHand'),
      align: 'end',
      nowrap: true,
      cell: (row) => format.quantity(row.quantity, row.unitLabel),
    },
    {
      key: 'movements',
      header: <span className="visually-hidden">{t('inventory:balances.movements')}</span>,
      align: 'end',
      nowrap: true,
      cell: (row) => (
        <Link
          to={`/inventory/movements?itemId=${row.itemId}&locationId=${row.locationId}${onDate ? `&to=${onDate}` : ''}`}
          aria-label={t('inventory:balances.movementsOf', { item: row.itemCode, location: row.locationCode })}
        >
          {t('inventory:balances.movements')}
        </Link>
      ),
    },
    ...(canCount
      ? [
          {
            key: 'count',
            header: <span className="visually-hidden">{t('inventory:balances.count')}</span>,
            align: 'end' as const,
            nowrap: true,
            cell: (row: Balance) =>
              open.has(row.locationId) &&
              countable.has(row.itemId) && (
                <Link
                  to={`/inventory/count?locationId=${row.locationId}&itemId=${row.itemId}`}
                  aria-label={t('inventory:balances.countOf', { item: row.itemCode, location: row.locationCode })}
                >
                  {t('inventory:balances.count')}
                </Link>
              ),
          },
        ]
      : []),
  ];

  return (
    <div className="ui-stack">
      <PageHeader title={t('inventory:balances.title')} description={t('inventory:balances.description')} />
      <div className="ui-filters">
        <LocationFilter value={list.filters.locationId} onChange={(value) => list.setFilter('locationId', value)} />
        <ItemFilter value={list.filters.itemId} onChange={(value) => list.setFilter('itemId', value)} />
        <SelectField
          label={t('inventory:fields.category')}
          value={list.filters.categoryCode}
          onChange={(event) => list.setFilter('categoryCode', event.target.value)}
          placeholder={t('inventory:allCategories')}
          options={(categories.data ?? []).map((category) => ({
            value: category.categoryCode,
            label: category.categoryLabel,
          }))}
        />
        <DateField
          label={t('inventory:balances.onDate')}
          hint={t('inventory:balances.onDateHint')}
          optional
          value={list.filters.onDate}
          onChange={(event) => list.setFilter('onDate', event.target.value)}
        />
        <CheckboxField
          label={t('inventory:balances.includeZero')}
          checked={list.filters.includeZero === 'true'}
          onChange={(event) => list.setFilter('includeZero', String(event.target.checked))}
        />
      </div>
      <QueryView
        query={balances}
        isEmpty={(page) => page.total === 0}
        empty={filtered ? t('shared:states.emptyFiltered') : t('inventory:balances.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('inventory:balances.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => `${row.locationId}-${row.itemId}`}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
