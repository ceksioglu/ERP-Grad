import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '../api/saves';
import { Button } from './Button';
import { Message, ProblemMessage } from './Messages';

/**
 * What happened to a save, with its Retry or Refresh, above the form's buttons (pass them as children). Put one under
 * every form and next to every action that saves.
 */
export function SaveBar<Data>({ save, children }: { save: Save<Data>; children?: ReactNode }) {
  const { t } = useTranslation();
  return (
    <div className="ui-save-bar">
      {save.status === 'saving' && <Message tone="info">{t('shared:save.saving')}</Message>}
      {save.status === 'pending' && (
        <Message
          tone="warning"
          action={
            <Button variant="primary" onClick={() => void save.retry()}>
              {t('shared:actions.retry')}
            </Button>
          }
        >
          {t('shared:save.pending')}
        </Message>
      )}
      {save.status === 'refused' && save.problem && <ProblemMessage problem={save.problem} />}
      {save.status === 'saved' && <Message tone="success">{t('shared:save.saved')}</Message>}
      {save.status === 'refreshFailed' && (
        <Message
          tone="warning"
          action={<Button onClick={() => void save.refresh()}>{t('shared:actions.refresh')}</Button>}
        >
          {t('shared:save.refreshFailed')}
        </Message>
      )}
      {children && <div className="ui-row">{children}</div>}
    </div>
  );
}
