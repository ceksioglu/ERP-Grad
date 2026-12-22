import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api, read } from '@/shared/api/client';
import { keepPreviousPage } from '@/shared/list-params';
import { stockKeys } from '../stock/queries';
import type { Unit } from './values';

/** Under stockKeys.all: a transfer is a posting, and every posting refreshes stockKeys.all. */
export const transferKeys = {
  all: [...stockKeys.all, 'transfers'] as const,
  list: (query: TransferQuery) => [...transferKeys.all, 'list', query] as const,
  one: (id: number) => [...transferKeys.all, 'one', id] as const,
};

export interface TransferQuery {
  itemId?: number;
  locationId?: number;
  page: number;
  pageSize: number;
}

export function useTransfers(query: TransferQuery) {
  return useQuery({
    queryKey: transferKeys.list(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/stock/transfers', { params: { query }, signal }), signal),
    placeholderData: keepPreviousPage(query),
  });
}

export function useTransfer(id: number) {
  return useQuery({
    queryKey: transferKeys.one(id),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/stock/transfers/{id}', { params: { path: { id } }, signal }), signal),
  });
}

/** What the new transfer form shows of the stock as it is now. */
const formKey = [...stockKeys.all, 'transfer-form'] as const;

/** Reads again what the form shows: a refused transfer can mean the stock has moved meanwhile. */
export function useReloadTransferForm() {
  const client = useQueryClient();
  return () => client.invalidateQueries({ queryKey: formKey });
}

/** What each location holds of one item now, for the "from" picker. Waits until the item is chosen. */
export function useItemStock(itemId: number | undefined) {
  const query = { itemId, page: 1, pageSize: 200 };
  return useQuery({
    queryKey: [...formKey, 'item-stock', query] as const,
    queryFn: ({ signal }) => read((signal) => api.GET('/api/stock/balances', { params: { query }, signal }), signal),
    enabled: itemId !== undefined,
    select: (page) => new Map(page.items.map((row) => [row.locationId, row.quantity])),
  });
}

/** Every unit the filter finds, page after page: a choice between units has to offer them all. */
async function allUnits(
  filter: { itemId?: number; locationId?: number; transferId?: number },
  signal: AbortSignal,
): Promise<Unit[]> {
  const units: Unit[] = [];
  for (let page = 1; ; page++) {
    const query = { ...filter, page, pageSize: 200 };
    const answer = await read((signal) => api.GET('/api/item-units', { params: { query }, signal }), signal);
    units.push(...answer.items);
    if (answer.items.length === 0 || units.length >= answer.total) return units;
  }
}

/** The units of a serial-numbered item at one location, which can be moved from there. Waits until both are known. */
export function useUnitsAt(itemId: number | undefined, locationId: number | undefined) {
  return useQuery({
    queryKey: [...formKey, 'units', { itemId, locationId }] as const,
    queryFn: ({ signal }) => allUnits({ itemId, locationId }, signal),
    enabled: itemId !== undefined && locationId !== undefined,
  });
}

/** The units a transfer moved: none for an item without serial numbers. */
export function useTransferUnits(transferId: number, enabled: boolean) {
  return useQuery({
    queryKey: [...transferKeys.one(transferId), 'units'] as const,
    queryFn: ({ signal }) => allUnits({ transferId }, signal),
    enabled,
  });
}
