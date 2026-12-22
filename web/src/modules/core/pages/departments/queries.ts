import { useQuery } from '@tanstack/react-query';
import { readAllPages } from '@/shared/api/all-pages';
import { api, read } from '@/shared/api/client';

/** Query keys: a save reloads everything under `all`, the work centres' department picker too. */
export const departmentKeys = {
  all: ['core', 'departments'] as const,
  list: (query: DepartmentListQuery) => [...departmentKeys.all, 'list', query] as const,
  one: (id: number) => [...departmentKeys.all, 'one', id] as const,
  every: () => [...departmentKeys.all, 'every'] as const,
};

export interface DepartmentListQuery {
  includeInactive: boolean;
  page: number;
  pageSize: number;
}

/** No placeholderData: under a new filter, the old rows would look like its answer. */
export function useDepartmentList(query: DepartmentListQuery) {
  return useQuery({
    queryKey: departmentKeys.list(query),
    queryFn: ({ signal }) => read((signal) => api.GET('/api/departments', { params: { query }, signal }), signal),
  });
}

export function useDepartment(id: number) {
  return useQuery({
    queryKey: departmentKeys.one(id),
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/departments/{id}', { params: { path: { id } }, signal }), signal),
  });
}

/**
 * Every department, retired ones too: the parent picker needs the whole tree to leave out the departments below the one
 * being changed.
 */
export function useAllDepartments() {
  return useQuery({
    queryKey: departmentKeys.every(),
    queryFn: async ({ signal }) => ({
      items: await readAllPages((paging) =>
        read(
          (signal) => api.GET('/api/departments', { params: { query: { includeInactive: true, ...paging } }, signal }),
          signal,
        ),
      ),
    }),
  });
}
