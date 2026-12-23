import type { UseQueryResult } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError, noAnswer } from '../api/problems';
import { Button } from './Button';
import { ProblemMessage } from './Messages';

/**
 * Shows a query's loading, error and empty states, and its data once it's there. Every list and details page has all
 * three states (docs/frontend-guide.md, section 6). Retry here only reads again.
 */
export function QueryView<T>({
  query,
  children,
  isEmpty,
  empty,
  keepDataOnTransientError = false,
}: {
  query: UseQueryResult<T, Error>;
  children: (data: T) => ReactNode;
  /** For lists: when to show the empty state instead. */
  isEmpty?: (data: T) => boolean;
  empty?: ReactNode;
  /** Keep mounted data on a failed background read only; the caller must block stale writes. */
  keepDataOnTransientError?: boolean;
}) {
  const { t } = useTranslation();
  if (query.isPending) {
    return (
      <p className="ui-state" role="status">
        {t('shared:states.loading')}
      </p>
    );
  }
  const problem = query.isError ? (query.error instanceof ApiError ? query.error.problem : noAnswer) : null;
  const errorMessage = problem ? (
    <ProblemMessage
      problem={problem}
      action={
        <Button onClick={() => void query.refetch()} busy={query.isFetching}>
          {t('shared:actions.retry')}
        </Button>
      }
    />
  ) : null;
  const keepData = keepDataOnTransientError && problem && (problem.status === 0 || problem.status >= 500);
  if (query.data === undefined || (problem && !keepData)) return errorMessage;
  return (
    <>
      {errorMessage}
      {isEmpty?.(query.data) ? <p className="ui-state">{empty ?? t('shared:states.empty')}</p> : children(query.data)}
    </>
  );
}
