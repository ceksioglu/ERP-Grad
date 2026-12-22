import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import { Button, DataTable, DateField, PageHeader, Pager, QueryView, type Column } from '@/shared/ui';
import { useWeeklyProduction } from './queries';
import { addDays, dayFilter, mondayOf, today, type WeeklyProductionRow } from './values';

/**
 * Planned against received production for one week, Monday to Sunday, one row per item. The week is in the address
 * (weekStart, its Monday); this week when it isn't. Any day chosen opens the week it's in.
 */
export function WeeklyProductionPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const list = useListParams({ weekStart: '' });
  const weekStart = mondayOf(dayFilter(list.filters.weekStart) ?? today());
  const weekEnd = addDays(weekStart, 6);
  const report = useWeeklyProduction({ weekStart, page: list.page, pageSize: list.pageSize });
  const week = (day: string) => list.setFilter('weekStart', mondayOf(day));

  const signed = (value: number, unit: string) =>
    value > 0
      ? `+${format.quantity(value, unit)}`
      : value < 0
        ? `−${format.quantity(-value, unit)}`
        : format.quantity(0, unit);

  const columns: Column<WeeklyProductionRow>[] = [
    { key: 'item', header: t('manufacturing:orders.fields.item'), cell: (row) => `${row.itemCode} – ${row.itemName}` },
    {
      key: 'ordersDue',
      header: t('manufacturing:reports.weeklyProduction.ordersDue'),
      align: 'end',
      cell: (row) => row.ordersDue,
    },
    {
      key: 'planned',
      header: t('manufacturing:reports.weeklyProduction.planned'),
      align: 'end',
      nowrap: true,
      cell: (row) => format.quantity(row.plannedQuantity, row.unitLabel),
    },
    {
      key: 'receipts',
      header: t('manufacturing:reports.weeklyProduction.receipts'),
      align: 'end',
      cell: (row) => (
        <Link
          to={`../production-receipts?itemId=${row.itemId}&from=${weekStart}&to=${weekEnd}`}
          aria-label={t('manufacturing:reports.weeklyProduction.receiptsOf', { item: row.itemCode })}
        >
          {row.receipts}
        </Link>
      ),
    },
    {
      key: 'received',
      header: t('manufacturing:reports.weeklyProduction.received'),
      align: 'end',
      nowrap: true,
      cell: (row) => format.quantity(row.receivedQuantity, row.unitLabel),
    },
    {
      key: 'difference',
      header: t('manufacturing:reports.weeklyProduction.difference'),
      align: 'end',
      nowrap: true,
      cell: (row) => signed(row.difference, row.unitLabel),
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('manufacturing:reports.weeklyProduction.title')}
        description={t('manufacturing:reports.weeklyProduction.description')}
        back=".."
      />
      <div className="ui-filters">
        <DateField
          label={t('manufacturing:reports.weeklyProduction.week')}
          hint={t('manufacturing:reports.weeklyProduction.weekHint')}
          value={weekStart}
          onChange={(event) => event.target.value && week(event.target.value)}
        />
        <div className="ui-row">
          <Button onClick={() => week(addDays(weekStart, -7))}>
            {t('manufacturing:reports.weeklyProduction.previous')}
          </Button>
          <Button onClick={() => week(addDays(weekStart, 7))}>
            {t('manufacturing:reports.weeklyProduction.next')}
          </Button>
        </div>
      </div>
      <h2>
        {t('manufacturing:reports.weeklyProduction.range', { from: format.date(weekStart), to: format.date(weekEnd) })}
      </h2>
      <QueryView
        query={report}
        isEmpty={(page) => page.total === 0}
        empty={t('manufacturing:reports.weeklyProduction.empty')}
      >
        {(page) => (
          <>
            <DataTable
              caption={t('manufacturing:reports.weeklyProduction.title')}
              columns={columns}
              rows={page.items}
              rowKey={(row) => row.itemId}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={list.setPage} />
          </>
        )}
      </QueryView>
    </div>
  );
}
