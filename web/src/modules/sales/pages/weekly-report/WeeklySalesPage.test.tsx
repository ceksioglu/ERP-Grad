import { focusManager } from '@tanstack/react-query';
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
const date = () => screen.getByLabelText('Choose any day in the week');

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
  expect(screen.getByRole('heading', { name: 'Totals by currency' })).toBeVisible();
  expect(screen.getByRole('heading', { name: 'Net confirmed orders (before VAT)' })).toBeVisible();
  expect(within(totals).getAllByRole('cell')[1]).toHaveClass('ui-table__end');
  expect(within(totals).getAllByRole('cell')[2]).toHaveClass('ui-table__end');
  expect(screen.getByText(/excluding|before VAT/i, { selector: 'p' })).toBeInTheDocument();
  expect(mock.writes()).toHaveLength(0);
});

it('normalises a chosen day to Monday, persists it in the address, and navigates weeks', async () => {
  const mock = fakeApi({
    [route]: ({ query }) => json(200, query.get('weekStart') === '2026-12-28' ? empty : current),
  });
  const app = renderApp(path, [Roles.Sales]);
  await screen.findByText('TRY-ORDER');
  fireEvent.change(date(), { target: { value: '2026-12-30' } });
  expect(screen.queryByText('TRY-ORDER')).not.toBeInTheDocument();
  expect(await screen.findByText('No confirmed orders this week.')).toBeInTheDocument();
  expect(date()).toHaveValue('2026-12-28');
  expect(app.router.state.location.search).toBe('?weekStart=2026-12-28');
  expect(mock.to('GET', apiPath)[1]?.query.get('weekStart')).toBe('2026-12-28');
  const address = path + app.router.state.location.search;
  app.unmount();
  const reopened = renderApp(address, [Roles.Sales]);
  expect(await screen.findByText('No confirmed orders this week.')).toBeInTheDocument();
  expect(date()).toHaveValue('2026-12-28');
  const user = userEvent.setup();
  await user.click(screen.getByRole('button', { name: 'Previous week' }));
  expect(await screen.findByText('TRY-ORDER')).toBeInTheDocument();
  expect(reopened.router.state.location.search).toBe('?weekStart=2026-12-21');
  await user.click(screen.getByRole('button', { name: 'Next week' }));
  expect(await screen.findByText('No confirmed orders this week.')).toBeInTheDocument();
  await user.click(screen.getByRole('button', { name: 'This week (Istanbul)' }));
  expect(await screen.findByText('TRY-ORDER')).toBeInTheDocument();
  expect(reopened.router.state.location.search).toBe('');
  expect(mock.writes()).toHaveLength(0);
});

it('keeps the result visible while the same week is refetched', async () => {
  let release!: (response: Response) => void;
  const held = new Promise<Response>((resolve) => {
    release = resolve;
  });
  let requests = 0;
  const mock = fakeApi({ [route]: () => (++requests === 1 ? json(200, current) : held) });
  renderApp(path, [Roles.Sales]);
  await screen.findByText('TRY-ORDER');
  try {
    focusManager.setFocused(false);
    focusManager.setFocused(true);
    await waitFor(() => expect(mock.to('GET', apiPath)).toHaveLength(2));
    expect(screen.getByText('TRY-ORDER')).toBeVisible();
    await act(async () => release(json(200, current)));
    expect(await screen.findByText('TRY-ORDER')).toBeVisible();
  } finally {
    focusManager.setFocused(undefined);
  }
});

it('guards the supported date limits and malformed shared links', async () => {
  const mock = fakeApi({
    [route]: ({ query }) => json(200, { ...empty, weekStart: query.get('weekStart') ?? dates.weekStart }),
  });
  const app = renderApp(path + '?weekStart=2000-01-03', [Roles.Sales]);
  await screen.findByText('No confirmed orders this week.');
  expect(screen.getByRole('button', { name: 'Previous week' })).toBeDisabled();
  fireEvent.change(date(), { target: { value: '2099-12-31' } });
  expect(date()).toHaveValue('2099-12-28');
  expect(screen.getByRole('button', { name: 'Next week' })).toBeDisabled();
  app.unmount();
  renderApp(path + '?weekStart=2026-02-31', [Roles.Sales]);
  expect(await screen.findByText('No confirmed orders this week.')).toBeInTheDocument();
  expect(mock.to('GET', apiPath).at(-1)?.query.toString()).toBe('');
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
  fireEvent.change(date(), { target: { value: '2026-12-14' } });
  await waitFor(() => expect(mock.to('GET', apiPath)).toHaveLength(2));
  fireEvent.change(date(), { target: { value: '2026-12-28' } });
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
