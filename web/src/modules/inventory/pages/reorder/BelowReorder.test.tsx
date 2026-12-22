import { screen, within } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page } from '@/test/fake-api';
import { renderApp } from '@/test/render';

// The reorder list, with the API's answers faked. The API's query has its test in tests/Erp.IntegrationTests.

describe('below reorder level', () => {
  it('shows each item with its level, what is on hand and how much is missing, and links its stock', async () => {
    fakeApi({
      'GET /api/stock/below-reorder': () =>
        json(
          200,
          page([
            {
              itemId: 50,
              itemCode: 'OAK-BOARD',
              itemName: 'Oak board',
              unitCode: 'M2',
              unitLabel: 'm²',
              reorderLevel: 20,
              onHand: 12.5,
              shortfall: 7.5,
            },
          ]),
        ),
    });
    renderApp('/inventory/below-reorder', [Roles.Purchasing]);

    const table = await screen.findByRole('table', { name: 'Below reorder level' });
    const row = within(table).getByText('OAK-BOARD – Oak board').closest('tr')!;
    expect(within(row).getByText('20 m²')).toBeInTheDocument();
    expect(within(row).getByText('12.5 m²')).toBeInTheDocument();
    expect(within(row).getByText('7.5 m²')).toBeInTheDocument();
    expect(within(row).getByRole('link', { name: 'Stock of OAK-BOARD' })).toHaveAttribute(
      'href',
      '/inventory/stock?itemId=50&includeZero=true',
    );
  });

  it('says when nothing is below its level', async () => {
    fakeApi({ 'GET /api/stock/below-reorder': () => json(200, page([])) });
    renderApp('/inventory/below-reorder', [Roles.Production]);

    expect(await screen.findByText('No item is below its reorder level.')).toBeInTheDocument();
  });
});
