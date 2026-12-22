import { useQuery } from '@tanstack/react-query';
import { api, read } from '@/shared/api/client';

/** Query keys: a save reloads everything under `all`. */
export const closedPeriodKeys = {
  all: ['admin', 'closed-period'] as const,
};

/** The last closed day, if any, and every move of it, the latest first. */
export function useClosedPeriod() {
  return useQuery({
    queryKey: closedPeriodKeys.all,
    queryFn: ({ signal }) => read((signal) => api.GET('/api/closed-period', { signal }), signal),
    refetchOnWindowFocus: true, // back on a tab left open overnight: one more day can be closed
  });
}
