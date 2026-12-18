import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { Problem } from '../api/problems';
import { problemText } from './problem-text';

export type MessageTone = 'info' | 'success' | 'warning' | 'danger';

/** A message box, with an optional action (such as Retry) on its right. */
export function Message({ tone, children, action }: { tone: MessageTone; children: ReactNode; action?: ReactNode }) {
  const urgent = tone === 'danger' || tone === 'warning';
  return (
    <div className={`ui-message ui-message--${tone}`} role={urgent ? 'alert' : 'status'}>
      <p>{children}</p>
      {action}
    </div>
  );
}

/** An API error, in the user's language. */
export function ProblemMessage({ problem, action }: { problem: Problem; action?: ReactNode }) {
  const { t } = useTranslation();
  return (
    <Message tone="danger" action={action}>
      {problemText(problem, t)}
    </Message>
  );
}
