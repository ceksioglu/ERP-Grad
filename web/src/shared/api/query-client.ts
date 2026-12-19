import { QueryClient } from '@tanstack/react-query';
import { ApiError } from './problems';

/**
 * Reads try once more when no answer came or the server failed; a refusal (4xx) is final. Answers stay fresh for
 * 30 seconds; a save reloads what it changed (useSave's refresh).
 */
export function newQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        retry: (failures, error) =>
          failures < 1 && error instanceof ApiError && (error.problem.status === 0 || error.problem.status >= 500),
        staleTime: 30_000,
        refetchOnWindowFocus: false,
      },
    },
  });
}
