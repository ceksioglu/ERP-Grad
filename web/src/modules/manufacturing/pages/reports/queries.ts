import { useQuery } from '@tanstack/react-query';
import { readAllPages } from '@/shared/api/all-pages';
import { api, read } from '@/shared/api/client';

// The reports only read. Each time one opens, it asks the API again (staleTime 0), so a receipt posted a moment ago on
// an order's page is in it. They keep no previous answer on screen while a new one loads: after a filter or week
// changes, the old rows would show under the new heading.
const fresh = { staleTime: 0 };

export const reportKeys = {
  all: ['manufacturing', 'reports'] as const,
  late: (query: LateOrdersQuery) => [...reportKeys.all, 'late-orders', query] as const,
  weekly: (query: WeeklyQuery) => [...reportKeys.all, 'weekly-production', query] as const,
  receipts: (query: ReceiptsQuery) => [...reportKeys.all, 'production-receipts', query] as const,
};

interface Paging {
  page: number;
  pageSize: number;
}

export interface LateOrdersQuery extends Paging {
  kind?: string;
  itemId?: number;
  responsibleEmployeeId?: number;
  from?: string;
  to?: string;
}

export interface WeeklyQuery extends Paging {
  weekStart: string;
}

export interface ReceiptsQuery extends Paging {
  from?: string;
  to?: string;
  productionOrderId?: number;
  itemId?: number;
  locationId?: number;
}

export function useLateOrders(query: LateOrdersQuery) {
  return useQuery({
    queryKey: reportKeys.late(query),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/production-orders/late', { params: { query }, signal }), signal),
    ...fresh,
  });
}

export function useWeeklyProduction(query: WeeklyQuery) {
  return useQuery({
    queryKey: reportKeys.weekly(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/weekly-production', { params: { query }, signal }), signal),
    ...fresh,
  });
}

export function useProductionReceipts(query: ReceiptsQuery) {
  return useQuery({
    queryKey: reportKeys.receipts(query),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/production-receipts', { params: { query }, signal }), signal),
    ...fresh,
  });
}

/** Every location, retired ones too: goods were received into them before they retired. */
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
