import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api, read } from '@/shared/api/client';
import { planKeys } from '../plans/queries';
import type { OrderStatus } from './values';

/** Query keys: a save reloads what it changed. */
export const orderKeys = {
  all: ['manufacturing', 'orders'] as const,
  lists: () => [...orderKeys.all, 'list'] as const,
  list: (query: OrderListQuery) => [...orderKeys.lists(), query] as const,
  one: (id: number) => [...orderKeys.all, 'one', id] as const,
  receipts: (id: number) => [...orderKeys.all, 'receipts', id] as const,
  units: (id: number) => [...orderKeys.all, 'units', id] as const,
};

/** Stock changes with every issue, return and receipt. */
export const stockKey = ['inventory', 'stock'] as const;

export interface OrderListQuery {
  status?: OrderStatus;
  planId?: number;
  page: number;
  pageSize: number;
}

export function useOrders(query: OrderListQuery) {
  return useQuery({
    queryKey: orderKeys.list(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/production-orders', { params: { query }, signal }), signal),
    placeholderData: keepPreviousData,
  });
}

export function useOrder(id: number) {
  return useQuery({
    queryKey: orderKeys.one(id),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/production-orders/{id}', { params: { path: { id } }, signal }), signal),
  });
}

/** The order's receipts, the latest first (200 is more than one order gets). */
export function useOrderReceipts(id: number) {
  return useQuery({
    queryKey: orderKeys.receipts(id),
    queryFn: ({ signal }) =>
      read(
        (signal) =>
          api.GET('/api/production-receipts', { params: { query: { productionOrderId: id, pageSize: 200 } }, signal }),
        signal,
      ),
  });
}

/** The serial numbers the order made, for a serialized item. */
export function useOrderUnits(id: number, enabled: boolean) {
  return useQuery({
    queryKey: orderKeys.units(id),
    queryFn: ({ signal }) =>
      read(
        (signal) => api.GET('/api/item-units', { params: { query: { productionOrderId: id, pageSize: 200 } }, signal }),
        signal,
      ),
    enabled,
  });
}

/** One item: whether it's serialized. */
export function useItem(id: number) {
  return useQuery({
    queryKey: ['core', 'items', 'one', id],
    queryFn: ({ signal }) => read((signal) => api.GET('/api/items/{id}', { params: { path: { id } }, signal }), signal),
    staleTime: 5 * 60_000,
  });
}

/** Locations in use, by code. */
export function useLocations() {
  return useQuery({
    queryKey: ['inventory', 'locations', 'active'],
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/stock-locations', { params: { query: { pageSize: 200 } }, signal }), signal),
    staleTime: 5 * 60_000,
  });
}

/** What each location holds of an item now, so a material's location shows its stock. */
export function useStockOfItem(itemId: number | null) {
  return useQuery({
    queryKey: [...stockKey, 'balances', itemId],
    queryFn: ({ signal }) =>
      read(
        (signal) => api.GET('/api/stock/balances', { params: { query: { itemId: itemId!, pageSize: 200 } }, signal }),
        signal,
      ),
    enabled: itemId !== null,
  });
}

/** Employees who work here now, to make one responsible for an order. */
export function useActiveEmployees() {
  return useQuery({
    queryKey: ['core', 'employees', 'active'],
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/employees', { params: { query: { pageSize: 200 } }, signal }), signal),
    staleTime: 5 * 60_000,
  });
}

/** Approved plans: the ones that take production orders. */
export function useApprovedPlans() {
  return useQuery({
    queryKey: ['manufacturing', 'plans', 'list', { status: 'APPROVED', page: 1, pageSize: 200 }],
    queryFn: ({ signal }) =>
      read(
        (signal) =>
          api.GET('/api/production-plans', { params: { query: { status: 'APPROVED', pageSize: 200 } }, signal }),
        signal,
      ),
  });
}

/** A plan with its lines, once one is chosen; shares the plan page's cache. */
export function useChosenPlan(planId: number) {
  return useQuery({
    queryKey: planKeys.one(planId),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/production-plans/{id}', { params: { path: { id: planId } }, signal }), signal),
    enabled: planId > 0,
  });
}
