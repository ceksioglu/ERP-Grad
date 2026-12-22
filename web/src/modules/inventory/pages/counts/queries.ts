import { useQuery } from '@tanstack/react-query';
import { api, read } from '@/shared/api/client';
import { stockKeys } from '../stock/queries';

/**
 * What the system holds of one item at one location, now or at the end of a past day: what a count is compared with.
 * 0 when the location never had any. Waits until both are chosen.
 */
export function useRecorded(locationId: number | undefined, itemId: number | undefined, onDate: string | undefined) {
  const query = { locationId, itemId, onDate, includeZero: true, page: 1, pageSize: 1 };
  return useQuery({
    queryKey: [...stockKeys.all, 'recorded', query] as const,
    queryFn: ({ signal }) => read((signal) => api.GET('/api/stock/balances', { params: { query }, signal }), signal),
    enabled: locationId !== undefined && itemId !== undefined,
    select: (page) => page.items[0]?.quantity ?? 0,
  });
}
