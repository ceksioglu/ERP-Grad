import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';

const path = '/sales/weekly-report';
const apiPath = '/api/weekly-sales';
const route = 'GET ' + apiPath;
const dates = { weekStart: '2026-12-21', weekEndExclusive: '2026-12-28' };
const current = {
  ...dates,
  rows: [
    { orderNo: 'USD-ORDER', orderedOn: '2026-12-22', currencyCode: 'USD', lineCount: 1, netOrderValue: 80 },
    { orderNo: 'TRY-ORDER', orderedOn: '2026-12-22', currencyCode: 'TRY', lineCount: 3, netOrderValue: 500 },
  ],
  totals: [
    { currencyCode: 'USD', orderCount: 1, netOrderValue: 80 },
    { currencyCode: 'TRY', orderCount: 1, netOrderValue: 500 },
  ],
};
const empty = { weekStart: '2026-12-28', weekEndExclusive: '2027-01-04', rows: [], totals: [] };
const date = () => screen.getByLabelText('Week starting (Monday)');
const save = () => screen.getByRole('button', { name: 'Show report' });

it('asks the server for the Istanbul current week and shows separate read-only currency totals', async () => {
  const mock = fakeApi({ [route]: () => json(200, current) });
  renderApp(path, [Roles.Sales]);
  expect(await screen.findByText('TRY-ORDER')).toBeInTheDocument();
  expect(date()).toHaveValue('2026-12-21');
  expect(mock.to('GET', apiPath)[0]?.query.toString()).toBe('');
  const totals = screen.getByRole('table', { name: 'Totals by currency' });
  expect(within(totals).getByText('TRY')).toBeInTheDocument();
  expect(within(totals).getByText('USD')).toBeInTheDocument();
  expect(within(totals).getAllByRole('row')).toHaveLength(3);
  expect(screen.getByText(/excluding|before VAT/i, { selector: 'p' })).toBeInTheDocument();
  expect(mock.writes()).toHaveLength(0);
});

it('hides the old result while editing, refuses non-Mondays, then handles a valid empty week', async () => {
  const mock = fakeApi({ [route]: ({ query }) => json(200, query.has('weekStart') ? empty : current) });
  renderApp(path, [Roles.Sales]);
  await screen.findByText('TRY-ORDER');
  fireEvent.change(date(), { target: { value: '2026-12-22' } });
  expect(screen.queryByText('TRY-ORDER')).not.toBeInTheDocument();
  expect(screen.getByText('Select a Monday between 2000 and 2099.')).toBeInTheDocument();
  expect(save()).toBeDisabled();
  expect(mock.to('GET', apiPath)).toHaveLength(1);
  fireEvent.change(date(), { target: { value: '2026-12-28' } });
  await userEvent.setup().click(save());
  expect(await screen.findByText('No confirmed orders this week.')).toBeInTheDocument();
  expect(mock.to('GET', apiPath)[1]?.query.get('weekStart')).toBe('2026-12-28');
  expect(screen.queryByRole('table')).not.toBeInTheDocument();
});

it('does not display a late earlier result or stale rows after the new week fails', async () => {
  let release!: (response: Response) => void;
  const held = new Promise<Response>((resolve) => {
    release = resolve;
  });
  const mock = fakeApi({
    [route]: ({ query }) => {
      const week = query.get('weekStart');
      if (week === '2026-12-14') return held;
      if (week === '2026-12-28') return problem(400, 'sales_invalid_report_week', 'Report rejected');
      return json(200, current);
    },
  });
  renderApp(path, [Roles.Sales]);
  await screen.findByText('TRY-ORDER');
  const user = userEvent.setup();
  fireEvent.change(date(), { target: { value: '2026-12-14' } });
  await user.click(save());
  await waitFor(() => expect(mock.to('GET', apiPath)).toHaveLength(2));
  fireEvent.change(date(), { target: { value: '2026-12-28' } });
  await user.click(save());
  expect(await screen.findByText('Report rejected')).toBeInTheDocument();
  await act(async () => release(json(200, { ...current, weekStart: '2026-12-14' })));
  expect(screen.queryByText('TRY-ORDER')).not.toBeInTheDocument();
  expect(screen.getByText('Report rejected')).toBeInTheDocument();
  expect(mock.writes()).toHaveLength(0);
});

it('supports signed-in report readers without offering Sales write controls', async () => {
  const mock = fakeApi({ [route]: () => json(200, current) });
  renderApp(path, [Roles.HR]);
  expect(await screen.findByText('TRY-ORDER')).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Create order' })).not.toBeInTheDocument();
  expect(mock.writes()).toHaveLength(0);
});
