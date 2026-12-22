import { useQuery } from '@tanstack/react-query';
import { api, read } from '@/shared/api/client';
import { keepPreviousPage } from '@/shared/list-params';
import { stockKeys } from '../stock/queries';

export interface ReorderQuery {
  page: number;
  pageSize: number;
}

/** Active items whose stock over all locations is below their reorder level. Under stockKeys.all: postings change it. */
export function useBelowReorder(query: ReorderQuery) {
  return useQuery({
    queryKey: [...stockKeys.all, 'below-reorder', query] as const,
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/stock/below-reorder', { params: { query }, signal }), signal),
    placeholderData: keepPreviousPage(query),
  });
}
