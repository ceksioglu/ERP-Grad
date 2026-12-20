import { useQuery } from '@tanstack/react-query';
import { api, read } from '@/shared/api/client';
import { keepPreviousPage } from '@/shared/list-params';
import { stockKeys } from '../stock/queries';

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

/** What each location holds of one item now, for the "from" picker. Waits until the item is chosen. */
export function useItemStock(itemId: number | undefined) {
  const query = { itemId, page: 1, pageSize: 200 };
  return useQuery({
    queryKey: [...stockKeys.all, 'item-stock', query] as const,
    queryFn: ({ signal }) => read((signal) => api.GET('/api/stock/balances', { params: { query }, signal }), signal),
    enabled: itemId !== undefined,
    select: (page) => new Map(page.items.map((row) => [row.locationId, row.quantity])),
  });
}
