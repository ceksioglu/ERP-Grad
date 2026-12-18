import type { TFunction } from 'i18next';
import type { Problem } from '../api/problems';

/** What to show for an API error: its own message, already translated, or a generic one when it has none. */
export function problemText(problem: Problem, t: TFunction): string {
  if (problem.status === 0) return t('shared:errors.noAnswer');
  return problem.title || t('shared:errors.generic', { status: problem.status });
}
