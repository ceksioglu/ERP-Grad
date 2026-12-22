import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { api, read } from '@/shared/api/client';
import type { components } from '@/shared/api/generated/schema';
import { useSession } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { Button, DataTable, DateField, PageHeader, QueryView, Section, type Column } from '@/shared/ui';

type Order = components['schemas']['WeeklySalesReportRow'];
type CurrencyTotal = components['schemas']['WeeklySalesCurrencyTotal'];

const firstMonday = '2000-01-03';
const lastMonday = '2099-12-28';

function validMonday(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value) || value < firstMonday || value > lastMonday) return false;
  const parsed = new Date(value + 'T00:00:00Z');
  return !Number.isNaN(parsed.getTime()) && parsed.getUTCDay() === 1 && parsed.toISOString().slice(0, 10) === value;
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
  const { t: shared } = useTranslation('shared');
  const format = useFormat();
  const [entered, setEntered] = useState<string>();
  // undefined asks the server for the Istanbul current week; null suspends the report while editing.
  const [week, setWeek] = useState<string | null>();
  const report = useQuery({
    queryKey: ['sales', 'weekly-report', userId, week ?? (week === null ? 'editing' : 'current')],
    queryFn: ({ signal }) =>
      read(
        (signal) =>
          api.GET('/api/weekly-sales', {
            ...(week == null ? {} : { params: { query: { weekStart: week } } }),
            signal,
          }),
        signal,
      ),
    enabled: week !== null,
    gcTime: 0,
  });
  const date = entered ?? report.data?.weekStart ?? '';
  const valid = validMonday(date);
  const error = entered && !valid ? t('weeklyReport.invalidDate') : undefined;
  const orderColumns: Column<Order>[] = [
    { key: 'orderedOn', header: t('weeklyReport.orderDate'), cell: (row) => format.date(row.orderedOn) },
    { key: 'orderNo', header: t('weeklyReport.orderNumber'), cell: (row) => row.orderNo },
    { key: 'currencyCode', header: t('weeklyReport.currency'), cell: (row) => row.currencyCode },
    { key: 'lineCount', header: t('weeklyReport.lines'), cell: (row) => format.quantity(row.lineCount) },
    {
      key: 'netOrderValue',
      header: t('weeklyReport.net'),
      cell: (row) => format.money(row.netOrderValue, row.currencyCode),
    },
  ];
  const totalColumns: Column<CurrencyTotal>[] = [
    { key: 'currencyCode', header: t('weeklyReport.currency'), cell: (row) => row.currencyCode },
    { key: 'orderCount', header: t('weeklyReport.orderCount'), cell: (row) => format.quantity(row.orderCount) },
    {
      key: 'netOrderValue',
      header: t('weeklyReport.net'),
      cell: (row) => format.money(row.netOrderValue, row.currencyCode),
    },
  ];

  return (
    <div className="ui-stack">
      <PageHeader title={t('weeklyReport.title')} description={t('weeklyReport.description')} />
      <Section title={t('weeklyReport.period')}>
        <form
          className="ui-stack"
          onSubmit={(event) => {
            event.preventDefault();
            if (!valid || (week !== null && report.fetchStatus !== 'idle')) return;
            if (week === date) void report.refetch();
            else setWeek(date);
          }}
        >
          <div className="ui-filters">
            <DateField
              label={t('weeklyReport.date')}
              value={date}
              min={firstMonday}
              max={lastMonday}
              error={error}
              onChange={(event) => {
                setEntered(event.currentTarget.value);
                setWeek(null);
              }}
            />
          </div>
          <div className="ui-row">
            <Button
              type="submit"
              variant="primary"
              disabled={!valid || (week !== null && report.fetchStatus !== 'idle')}
            >
              {t('weeklyReport.show')}
            </Button>
            <Button
              type="button"
              disabled={week === undefined && report.fetchStatus !== 'idle'}
              onClick={() => {
                setEntered(undefined);
                if (week === undefined) void report.refetch();
                else setWeek(undefined);
              }}
            >
              {t('weeklyReport.current')}
            </Button>
          </div>
        </form>
      </Section>
      {week === null ? (
        <p role="status" className="ui-state">
          {t('weeklyReport.choose')}
        </p>
      ) : report.isFetching ? (
        <p role="status" className="ui-state">
          {shared('states.loading')}
        </p>
      ) : (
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
                  <DataTable
                    caption={t('weeklyReport.confirmed')}
                    columns={orderColumns}
                    rows={result.rows}
                    rowKey={(row) => row.orderNo}
                  />
                  <DataTable
                    caption={t('weeklyReport.totals')}
                    columns={totalColumns}
                    rows={result.totals}
                    rowKey={(row) => row.currencyCode}
                  />
                </>
              )}
            </div>
          )}
        </QueryView>
      )}
    </div>
  );
}
