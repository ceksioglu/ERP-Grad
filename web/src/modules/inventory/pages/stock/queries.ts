import { useQuery } from '@tanstack/react-query';
import { readAllPages } from '@/shared/api/all-pages';
import { api, read } from '@/shared/api/client';
import { keepPreviousPage } from '@/shared/list-params';
import type { MovementType } from './values';

/** Query keys: stock changes with every posting, so screens that post refresh stockKeys.all. */
export const stockKeys = {
  all: ['inventory', 'stock'] as const,
  balances: (query: BalanceQuery) => [...stockKeys.all, 'balances', query] as const,
  movements: (query: MovementQuery) => [...stockKeys.all, 'movements', query] as const,
  movement: (id: number) => [...stockKeys.all, 'movement', id] as const,
};

export interface BalanceQuery {
  locationId?: number;
  itemId?: number;
  categoryCode?: string;
  onDate?: string;
  includeZero?: boolean;
  page: number;
  pageSize: number;
}

export interface MovementQuery {
  itemId?: number;
  locationId?: number;
  movementType?: MovementType;
  from?: string;
  to?: string;
  page: number;
  pageSize: number;
}

export function useBalances(query: BalanceQuery) {
  return useQuery({
    queryKey: stockKeys.balances(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/stock/balances', { params: { query }, signal }), signal),
    // A new date or filter hides the old rows until its answer arrives: today's balance must not show under a past day.
    placeholderData: keepPreviousPage(query),
  });
}

export function useMovements(query: MovementQuery) {
  return useQuery({
    queryKey: stockKeys.movements(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/stock/movements', { params: { query }, signal }), signal),
    placeholderData: keepPreviousPage(query),
  });
}

export function useMovement(id: number) {
  return useQuery({
    queryKey: stockKeys.movement(id),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/stock/movements/{id}', { params: { path: { id } }, signal }), signal),
  });
}

/** Every location, retired ones too: their history and stock still show. */
export function useAllLocations() {
  return useQuery({
    queryKey: ['inventory', 'locations', 'all'],
    queryFn: async ({ signal }) => ({
      items: await readAllPages((paging) =>
        read(
          (signal) =>
            api.GET('/api/stock-locations', { params: { query: { includeInactive: true, ...paging } }, signal }),
          signal,
        ),
      ),
    }),
    staleTime: 5 * 60_000,
  });
}

/** Every item, retired ones too, for the filters. */
export function useAllItems() {
  return useQuery({
    queryKey: ['core', 'items', 'all'],
    queryFn: async ({ signal }) => ({
      items: await readAllPages((paging) =>
        read(
          (signal) => api.GET('/api/items', { params: { query: { includeInactive: true, ...paging } }, signal }),
          signal,
        ),
      ),
    }),
    staleTime: 5 * 60_000,
  });
}

export function useCategories() {
  return useQuery({
    queryKey: ['core', 'item-categories'],
    queryFn: ({ signal }) => read((signal) => api.GET('/api/item-categories', { signal }), signal),
    staleTime: 5 * 60_000,
  });
}
