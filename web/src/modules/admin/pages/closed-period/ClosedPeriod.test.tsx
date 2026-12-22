import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';
import { addDays } from './values';

// The closed-period screen, with the API's answers faked. CORE-7 itself is tested in
// tests/Erp.IntegrationTests/Foundation/ClosedPeriodTests.cs; here, what the screen shows and sends.

const october = {
  closedThrough: '2026-10-31',
  closedById: 1,
  closedByNo: 'E-0001',
  closedByName: 'Mehmet Yılmaz',
  closedAt: '2026-11-03T09:15:00Z',
};
const november = { ...october, closedThrough: '2026-11-30', closedAt: '2026-12-02T08:00:00Z' };
const latestClosableDay = '2026-12-19'; // it's 20 December at the server
const open = { closedThrough: null, latestClosableDay, moves: [] };
const closedOctober = { closedThrough: '2026-10-31', latestClosableDay, moves: [october] };
const closedNovember = { closedThrough: '2026-11-30', latestClosableDay, moves: [november, october] };
const address = '/admin/closed-period';

describe('the closed period', () => {
  it('shows the last closed day, the first open one, and every move with who made it', async () => {
    fakeApi({ 'GET /api/closed-period': () => json(200, closedNovember) });
    renderApp(address, [Roles.Admin]);

    expect(
      await screen.findByText('Closed through Nov 30, 2026. Records can be dated from Dec 1, 2026 on.'),
    ).toBeInTheDocument();
    const rows = within(screen.getByRole('table', { name: 'History' }))
      .getAllByRole('row')
      .slice(1);
    expect(rows.map((row) => within(row).getAllByRole('cell')[0]!.textContent)).toEqual([
      'Nov 30, 2026',
      'Oct 31, 2026',
    ]);
    expect(rows[0]).toHaveTextContent('E-0001 · Mehmet Yılmaz');
  });

  it('says so when no period was ever closed', async () => {
    fakeApi({ 'GET /api/closed-period': () => json(200, open) });
    renderApp(address, [Roles.Admin]);

    expect(await screen.findByText(/^No period is closed yet, so/)).toBeInTheDocument();
    expect(screen.getByText('No period has been closed yet.')).toBeInTheDocument();
    expect(screen.getByLabelText('Last closed day')).toHaveAccessibleDescription('Before today.');
  });

  it('asks before closing, sends the day, and shows the new date', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'GET /api/closed-period': [json(200, closedOctober), json(200, closedNovember)],
      'PUT /api/closed-period': () => json(200, closedNovember),
    });
    renderApp(address, [Roles.Admin]);

    const day = await screen.findByLabelText('Last closed day');
    await user.type(day, '2026-11-30');
    await user.click(screen.getByRole('button', { name: 'Close period' }));
    const dialog = screen.getByRole('dialog', { name: 'Close every day through Nov 30, 2026?' });
    expect(dialog).toHaveTextContent("You can't undo it.");
    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));
    expect(server.writes()).toHaveLength(0);

    await user.click(screen.getByRole('button', { name: 'Close period' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Close period' }));

    expect(await screen.findByText(/^Closed through Nov 30, 2026/)).toBeInTheDocument();
    const [put, ...more] = server.writes();
    expect(more).toHaveLength(0);
    expect(put!.method).toBe('PUT');
    expect(put!.body).toEqual({ closedThrough: '2026-11-30' });
    expect(put!.headers.get('Idempotency-Key')).toBeTruthy();
    expect(screen.getByLabelText('Last closed day')).toHaveValue('');
  });

  it('checks the day before asking: one is chosen, before today, and later than the day already closed', async () => {
    const user = userEvent.setup();
    const server = fakeApi({ 'GET /api/closed-period': () => json(200, closedNovember) });
    renderApp(address, [Roles.Admin]);

    const day = await screen.findByLabelText('Last closed day');
    const close = screen.getByRole('button', { name: 'Close period' });
    const refused = async (value: string, message: string) => {
      await user.clear(day);
      if (value) await user.type(day, value);
      await user.click(close);
      expect(day).toBeInvalid();
      expect(day).toHaveAccessibleDescription(expect.stringContaining(message));
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    };
    await refused('', 'Fill this in.');
    await refused('2026-12-20', 'Choose a day before today');
    await refused('2026-11-30', 'Every day through Nov 30, 2026 is already closed.');
    await refused('2026-10-31', 'Every day through Nov 30, 2026 is already closed.');
    expect(server.writes()).toHaveLength(0);
  });

  // 30 minutes past midnight UTC on 22 December: it's still the 21st in Los Angeles, and already the 22nd in Istanbul.
  describe("the API's day decides, whatever day it is in the browser", () => {
    beforeEach(() => vi.useFakeTimers({ toFake: ['Date'], now: new Date('2026-12-22T00:30:00Z') }));
    afterEach(() => vi.useRealTimers());

    it.each([
      ['a day later than the browser thinks', '2026-12-21', '2026-12-22'],
      ['two days later', '2026-12-22', '2026-12-23'],
      ['a day earlier', '2026-12-20', '2026-12-21'],
    ])('%s', async (_, last, tooLate) => {
      const user = userEvent.setup();
      const server = fakeApi({
        'GET /api/closed-period': () => json(200, { ...closedNovember, latestClosableDay: last }),
        'PUT /api/closed-period': () => json(200, { ...closedNovember, closedThrough: last, latestClosableDay: last }),
      });
      renderApp(address, [Roles.Admin]);

      const day = await screen.findByLabelText('Last closed day');
      expect(day).toHaveAttribute('max', last);
      await user.type(day, tooLate);
      await user.click(screen.getByRole('button', { name: 'Close period' }));
      expect(await screen.findByText(/^Choose a day before today/)).toBeInTheDocument();
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();

      await user.clear(day);
      await user.type(day, last);
      await user.click(screen.getByRole('button', { name: 'Close period' }));
      await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Close period' }));
      await waitFor(() => expect(server.writes().map((call) => call.body)).toEqual([{ closedThrough: last }]));
    });
  });

  it('asks the API for its day again before refusing one, on a page left open past midnight', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'GET /api/closed-period': [
        json(200, closedNovember),
        json(200, { ...closedNovember, latestClosableDay: '2026-12-20' }),
      ],
    });
    renderApp(address, [Roles.Admin]);

    await user.type(await screen.findByLabelText('Last closed day'), '2026-12-20');
    await user.click(screen.getByRole('button', { name: 'Close period' }));

    expect(await screen.findByRole('dialog', { name: 'Close every day through Dec 20, 2026?' })).toBeInTheDocument();
    expect(server.to('GET', '/api/closed-period')).toHaveLength(2);
  });

  it("shows the API's refusal, such as when another Admin has just closed a later day, and keeps the day", async () => {
    const user = userEvent.setup();
    fakeApi({
      'GET /api/closed-period': () => json(200, closedOctober),
      'PUT /api/closed-period': () => problem(409, 'closed_period_backwards', 'Every day up to 2026-12-10 is closed.'),
    });
    renderApp(address, [Roles.Admin]);

    await user.type(await screen.findByLabelText('Last closed day'), '2026-11-30');
    await user.click(screen.getByRole('button', { name: 'Close period' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Close period' }));

    expect(await screen.findByText('Every day up to 2026-12-10 is closed.')).toBeInTheDocument();
    expect(screen.getByLabelText('Last closed day')).toHaveValue('2026-11-30');
  });

  it('lets anyone signed in read it, but only Admins close a period or have it in the menu', async () => {
    fakeApi({ 'GET /api/closed-period': () => json(200, closedNovember) });
    renderApp(address, [Roles.HR, Roles.Sales, Roles.Purchasing, Roles.Production]);

    expect(await screen.findByText(/^Closed through Nov 30, 2026/)).toBeInTheDocument();
    expect(screen.queryByLabelText('Last closed day')).not.toBeInTheDocument();
    const menu = screen.getByRole('navigation', { name: 'Menu' });
    expect(within(menu).queryByRole('link', { name: 'Closed period' })).not.toBeInTheDocument();
  });

  it('is in the menu for Admins', async () => {
    fakeApi({});
    renderApp('/', [Roles.Admin]);
    const menu = await screen.findByRole('navigation', { name: 'Menu' });
    await waitFor(() =>
      expect(within(menu).getByRole('link', { name: 'Closed period' })).toHaveAttribute('href', address),
    );
  });
});

describe('days', () => {
  it('are counted across months and years', () => {
    expect(addDays('2026-11-30', 1)).toBe('2026-12-01');
    expect(addDays('2027-01-01', -1)).toBe('2026-12-31');
    expect(addDays('2028-02-28', 1)).toBe('2028-02-29');
  });
});
