import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, read } from '@/shared/api/client';
import type { components } from '@/shared/api/generated/schema';
import { useSession } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { useListParams } from '@/shared/list-params';
import { Button, DataTable, DateField, PageHeader, QueryView, Section, type Column } from '@/shared/ui';

type Order = components['schemas']['WeeklySalesReportRow'];
type CurrencyTotal = components['schemas']['WeeklySalesCurrencyTotal'];

const firstMonday = '2000-01-03';
const lastDay = '2099-12-31';

function mondayOf(value: string): string | undefined {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value) || value < firstMonday || value > lastDay) return undefined;
  const parsed = new Date(value + 'T00:00:00Z');
  if (Number.isNaN(parsed.getTime()) || parsed.toISOString().slice(0, 10) !== value) return undefined;
  parsed.setUTCDate(parsed.getUTCDate() - ((parsed.getUTCDay() + 6) % 7));
  return parsed.toISOString().slice(0, 10);
}

function adjacentWeek(monday: string, days: number): string | undefined {
  const start = mondayOf(monday);
  if (!start) return undefined;
  const next = new Date(start + 'T00:00:00Z');
  next.setUTCDate(next.getUTCDate() + days);
  return mondayOf(next.toISOString().slice(0, 10));
}

/** The main router requires a signed-in session. The report API allows all signed-in readers. */
export function WeeklySalesPage() {
  const session = useSession();
  return session.status === 'signedIn' && session.user ? (
    <WeeklySalesReport key={session.user.userId} userId={session.user.userId} />
  ) : null;
}

function WeeklySalesReport({ userId }: { userId: number }) {
  const { t } = useTranslation('sales');
  const format = useFormat();
  const list = useListParams({ weekStart: '' });
  // A blank (or invalid shared-link) filter asks the server for Istanbul's current week.
  const week = mondayOf(list.filters.weekStart);
  const report = useQuery({
    queryKey: ['sales', 'weekly-report', userId, week ?? 'current'],
    queryFn: ({ signal }) =>
      read(
        (signal) =>
          api.GET('/api/weekly-sales', {
            ...(week === undefined ? {} : { params: { query: { weekStart: week } } }),
            signal,
          }),
        signal,
      ),
    gcTime: 0,
  });
  const date = week ?? report.data?.weekStart ?? '';
  const previous = adjacentWeek(date, -7);
  const next = adjacentWeek(date, 7);

  const orderColumns: Column<Order>[] = [
    { key: 'orderedOn', header: t('weeklyReport.orderDate'), cell: (row) => format.date(row.orderedOn) },
    { key: 'orderNo', header: t('weeklyReport.orderNumber'), cell: (row) => row.orderNo },
    { key: 'currencyCode', header: t('weeklyReport.currency'), cell: (row) => row.currencyCode },
    { key: 'lineCount', header: t('weeklyReport.lines'), cell: (row) => format.quantity(row.lineCount), align: 'end' },
    {
      key: 'netOrderValue',
      header: t('weeklyReport.net'),
      cell: (row) => format.money(row.netOrderValue, row.currencyCode),
      align: 'end',
      nowrap: true,
    },
  ];
  const totalColumns: Column<CurrencyTotal>[] = [
    { key: 'currencyCode', header: t('weeklyReport.currency'), cell: (row) => row.currencyCode },
    {
      key: 'orderCount',
      header: t('weeklyReport.orderCount'),
      cell: (row) => format.quantity(row.orderCount),
      align: 'end',
    },
    {
      key: 'netOrderValue',
      header: t('weeklyReport.net'),
      cell: (row) => format.money(row.netOrderValue, row.currencyCode),
      align: 'end',
      nowrap: true,
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader title={t('weeklyReport.title')} description={t('weeklyReport.description')} />
      <Section title={t('weeklyReport.period')}>
        <div className="ui-filters">
          <DateField
            label={t('weeklyReport.date')}
            value={date}
            min={firstMonday}
            max={lastDay}
            onChange={(event) => {
              const selected = event.currentTarget.value;
              if (!selected) list.setFilter('weekStart', '');
              else {
                const monday = mondayOf(selected);
                if (monday !== undefined) list.setFilter('weekStart', monday);
              }
            }}
          />
        </div>
        <div className="ui-row">
          <Button disabled={!previous} onClick={() => previous && list.setFilter('weekStart', previous)}>
            {t('weeklyReport.previous')}
          </Button>
          <Button disabled={!next} onClick={() => next && list.setFilter('weekStart', next)}>
            {t('weeklyReport.next')}
          </Button>
          <Button
            disabled={!list.filters.weekStart && report.fetchStatus !== 'idle'}
            onClick={() => {
              if (list.filters.weekStart) list.setFilter('weekStart', '');
              else void report.refetch();
            }}
          >
            {t('weeklyReport.current')}
          </Button>
        </div>
      </Section>
      <QueryView query={report}>
        {(result) => (
          <div className="ui-stack">
            <p>
              {t('weeklyReport.bounds', {
                start: format.date(result.weekStart),
                end: format.date(result.weekEndExclusive),
              })}
            </p>
            {result.rows.length === 0 ? (
              <p className="ui-state" role="status">
                {t('weeklyReport.empty')}
              </p>
            ) : (
              <>
                <Section title={t('weeklyReport.confirmed')}>
                  <DataTable
                    caption={t('weeklyReport.confirmed')}
                    columns={orderColumns}
                    rows={result.rows}
                    rowKey={(row) => row.orderNo}
                  />
                </Section>
                <Section title={t('weeklyReport.totals')}>
                  <DataTable
                    caption={t('weeklyReport.totals')}
                    columns={totalColumns}
                    rows={result.totals}
                    rowKey={(row) => row.currencyCode}
                  />
                </Section>
              </>
            )}
          </div>
        )}
      </QueryView>
    </div>
  );
}
