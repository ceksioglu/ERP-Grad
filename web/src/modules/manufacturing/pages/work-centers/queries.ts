import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { readAllPages } from '@/shared/api/all-pages';
import { api, read } from '@/shared/api/client';

/** Query keys: a save reloads everything under `all`. */
export const workCenterKeys = {
  all: ['manufacturing', 'work-centers'] as const,
  list: (query: WorkCenterListQuery) => [...workCenterKeys.all, 'list', query] as const,
  one: (id: number) => [...workCenterKeys.all, 'one', id] as const,
};

export interface WorkCenterListQuery {
  departmentId?: number;
  includeInactive: boolean;
  page: number;
  pageSize: number;
}

export function useWorkCenters(query: WorkCenterListQuery) {
  return useQuery({
    queryKey: workCenterKeys.list(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/work-centers', { params: { query }, signal }), signal),
    placeholderData: keepPreviousData, // the old page stays while the next one loads
  });
}

export function useWorkCenter(id: number) {
  return useQuery({
    queryKey: workCenterKeys.one(id),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/work-centers/{id}', { params: { path: { id } }, signal }), signal),
  });
}

/** Active departments, for the department filter and field. */
export function useDepartments() {
  return useQuery({
    queryKey: ['core', 'departments', 'active'],
    queryFn: async ({ signal }) => ({
      items: await readAllPages((query) =>
        read((signal) => api.GET('/api/departments', { params: { query }, signal }), signal),
      ),
    }),
    staleTime: 5 * 60_000,
  });
}
