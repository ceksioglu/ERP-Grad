import { useQuery } from '@tanstack/react-query';
import { api, read } from '@/shared/api/client';
import type { components } from '@/shared/api/generated/schema';

export type AssignmentOptions = components['schemas']['AssignmentOptions'];
export const assignmentKeys = { all: ['hr', 'assignment-history'] as const };

export type AssignmentHistoryRow = components['schemas']['AssignmentHistoryRow'];

export function useAssignmentOptions(startsOn?: string, enabled = true) {
  return useQuery({
    queryKey: [...assignmentKeys.all, 'options', startsOn ?? 'base'],
    queryFn: ({ signal }) =>
      read((signal) => api.GET('/api/hr/assignments/options', { params: { query: { startsOn } }, signal }), signal),
    enabled,
    refetchOnWindowFocus: 'always', // the server date can turn over even inside the cache freshness window
  });
}

export function useAssignmentHistory(employeeId: number) {
  return useQuery({
    queryKey: [...assignmentKeys.all, 'employee', employeeId],
    queryFn: ({ signal }) =>
      read(
        (signal) =>
          api.GET('/api/hr/assignments/history/{employeeId}', {
            params: { path: { employeeId } },
            signal,
          }),
        signal,
      ),
  });
}
