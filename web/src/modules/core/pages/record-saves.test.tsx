import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, type Reply } from '@/test/fake-api';
import { reconnect } from '@/test/reconnect';
import { renderApp } from '@/test/render';

// Changing a master record's fields and retiring it are two saves on one page. The API is slow or silent here: one must
// wait for the other, or for its Retry.

const records = [
  {
    path: '/master-data/items/12',
    api: '/api/items',
    retire: 'Retire',
    bringBack: 'Bring back into use',
    record: {
      itemId: 12,
      itemCode: 'MM-0001',
      itemName: 'Oak dining table',
      description: null,
      categoryCode: 'FINISHED_GOOD',
      categoryLabel: 'Finished good',
      unitCode: 'PIECE',
      unitLabel: 'Piece',
      isPurchasable: false,
      isManufacturable: true,
      isConsumable: false,
      isSellable: true,
      isSerialized: true,
      standardCost: 4200,
      listPrice: 8999.9,
      reorderLevel: 5,
      leadTimeDays: 14,
      isActive: true,
    },
  },
  {
    path: '/master-data/customers/1',
    api: '/api/customers',
    retire: 'Retire',
    bringBack: 'Bring back into use',
    record: {
      customerId: 1,
      customerCode: 'M-0001',
      customerName: 'Güneş Otel',
      customerType: 'CORPORATE',
      customerTypeLabel: 'Corporate',
      taxOffice: 'Bolu',
      taxNumber: '1234567890',
      contactPerson: null,
      email: null,
      phone: null,
      address: null,
      city: null,
      createdOn: '2026-11-02',
      isActive: true,
    },
  },
  {
    path: '/master-data/suppliers/1',
    api: '/api/suppliers',
    retire: 'Retire',
    bringBack: 'Bring back into use',
    record: {
      supplierId: 1,
      supplierCode: 'T-0001',
      supplierName: 'Kuzey Orman',
      taxOffice: 'Bolu',
      taxNumber: '5678901233',
      contactPerson: null,
      email: null,
      phone: null,
      address: null,
      city: null,
      paymentTermsDays: 45,
      isActive: true,
    },
  },
  {
    path: '/master-data/locations/1',
    api: '/api/stock-locations',
    retire: 'Retire',
    bringBack: 'Bring back into use',
    record: {
      locationId: 1,
      locationCode: 'DEPO-ANA',
      locationName: 'Ana Depo',
      locationType: 'WAREHOUSE',
      locationTypeLabel: 'Warehouse',
      isActive: true,
    },
  },
  {
    path: '/master-data/departments/8',
    api: '/api/departments',
    retire: 'Close',
    bringBack: 'Reopen',
    record: {
      departmentId: 8,
      departmentCode: 'URT',
      departmentName: 'Üretim',
      description: null,
      location: null,
      parentDepartmentId: null,
      parentDepartmentCode: null,
      isActive: true,
    },
  },
];

describe.each(records)('$path', ({ path, api, retire, bringBack, record }) => {
  const id = path.split('/').at(-1)!;
  const put = `PUT ${api}/{id}`;
  const deactivate = `POST ${api}/{id}/deactivate`;

  /** The record as the API has it, and an answer that comes only when told to. */
  function open(replies: (record: { isActive: boolean }) => Parameters<typeof fakeApi>[0]) {
    const saved = { ...record };
    const server = fakeApi({
      'GET /api/item-categories': () => json(200, [{ categoryCode: 'FINISHED_GOOD', categoryLabel: 'Finished good' }]),
      'GET /api/units': () => json(200, [{ unitCode: 'PIECE', unitLabel: 'Piece', allowsFractions: false }]),
      [`GET ${api}`]: () => json(200, page([saved])),
      [`GET ${api}/{id}`]: () => json(200, saved),
      ...replies(saved),
    });
    return { server, ...renderApp(path, [Roles.Admin]) };
  }
  function held() {
    let answer!: (reply: Reply) => void;
    const reply = new Promise<Reply>((resolve) => (answer = resolve));
    return { reply, answer };
  }
  const save = () => screen.findByRole('button', { name: 'Save' });
  const button = (name: string) => screen.getByRole('button', { name });

  it('waits with retiring until a slow change has its answer', async () => {
    const user = userEvent.setup();
    const { reply, answer } = held();
    const { server } = open(() => ({ [put]: () => reply, [deactivate]: () => json(200, {}) }));
    await waitFor(async () => expect(await save()).toBeEnabled());
    await user.click(await save());
    expect(button(retire)).toBeDisabled();
    answer(json(200, record));
    await waitFor(() => expect(button(retire)).toBeEnabled());
    expect(server.writes().map((call) => call.method)).toEqual(['PUT']);
  });

  it('waits with a change until a slow retirement has its answer, and then shows the retired record', async () => {
    const user = userEvent.setup();
    const { reply, answer } = held();
    const { server } = open((saved) => ({
      [put]: () => json(200, saved),
      [deactivate]: async () => {
        const answered = await reply;
        saved.isActive = false;
        return answered;
      },
    }));
    await waitFor(async () => expect(await save()).toBeEnabled());
    await user.click(button(retire));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: retire }));
    expect(await save()).toBeDisabled();
    await user.type(screen.getAllByRole('textbox')[0]!, '{Enter}'); // Enter in a field sends the form too
    expect(server.writes().map((call) => call.method)).toEqual(['POST']);

    answer(json(200, record));
    expect(await screen.findByRole('button', { name: bringBack })).toBeInTheDocument();
    await waitFor(async () => expect(await save()).toBeEnabled());
    await user.click(await save());
    await waitFor(() => expect(server.writes().map((call) => call.method)).toEqual(['POST', 'PUT']));
  });

  it.each([
    ['change', put, retire],
    ['retirement', deactivate, 'Save'],
  ])('keeps the other one waiting while a %s has no clear answer, until its Retry', async (_, route, other) => {
    const user = userEvent.setup();
    const { server, unmount } = open(() => ({ [route]: ['no answer', json(200, record)] }));
    await waitFor(async () => expect(await save()).toBeEnabled());
    if (route === put) await user.click(await save());
    else {
      await user.click(button(retire));
      await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: retire }));
    }
    await screen.findByRole('button', { name: 'Retry' });
    expect(button(other)).toBeDisabled();
    unmount(); // also after a reload
    renderApp(path, [Roles.Admin]);
    await user.click(await screen.findByRole('button', { name: 'Retry' }));
    await waitFor(() => expect(button(other)).toBeEnabled());
    const [first, second] = server.writes();
    expect(server.writes()).toHaveLength(2);
    expect(second!.headers.get('Idempotency-Key')).toBe(first!.headers.get('Idempotency-Key'));
  });

  it('holds an open question while the record is read again', async () => {
    const user = userEvent.setup();
    let reads = 0;
    const { server } = open((saved) => ({
      [`GET ${api}/{id}`]: () => (++reads === 1 ? json(200, saved) : 'never'),
      [deactivate]: () => json(200, {}),
    }));
    await waitFor(async () => expect(await save()).toBeEnabled());
    await user.click(button(retire));
    const confirm = within(screen.getByRole('dialog')).getByRole('button', { name: retire });
    reconnect();
    await waitFor(() => expect(confirm).toBeDisabled());
    await user.click(confirm);
    expect(server.writes()).toEqual([]);
    expect(id).toBe(String(Object.values(record)[0]));
  });
});
