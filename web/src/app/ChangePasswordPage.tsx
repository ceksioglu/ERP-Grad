import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { api, withTimeout } from '@/shared/api/client';
import { fieldErrors, toProblem, type Problem } from '@/shared/api/problems';
import { useSession } from '@/shared/api/session';
import { Button, Message, PageHeader, PasswordField, ProblemMessage } from '@/shared/ui';

/**
 * Changes the user's own password. Not through useSave: a pending save is kept in the browser for Retry, and a
 * password must never be. Success ends every sign-in of the account, so it signs out.
 */
export function ChangePasswordPage() {
  const { t } = useTranslation();
  const session = useSession();
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [repeat, setRepeat] = useState('');
  const [problem, setProblem] = useState<Problem | null>(null);
  const [mismatch, setMismatch] = useState(false);
  const [noAnswer, setNoAnswer] = useState(false);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setMismatch(next !== repeat);
    if (next !== repeat) return;
    setBusy(true);
    setProblem(null);
    setNoAnswer(false);
    const timeout = withTimeout();
    try {
      const { error, response } = await api.POST('/api/auth/password', {
        body: { currentPassword: current, newPassword: next },
        signal: timeout.signal,
      });
      if (response.ok) {
        session.signOut('passwordChanged');
        return;
      }
      if (response.status === 408 || response.status >= 500) setNoAnswer(true);
      else if (response.status !== 401) setProblem(toProblem(response.status, error));
    } catch {
      setNoAnswer(true);
    } finally {
      timeout.done();
      setBusy(false);
    }
  }

  const errors = fieldErrors(problem);
  return (
    <div className="ui-stack">
      <PageHeader title={t('app:password.title')} description={t('app:password.description')} />
      <form className="ui-card ui-stack app-narrow" onSubmit={submit}>
        {noAnswer && <Message tone="warning">{t('app:password.noAnswer')}</Message>}
        {problem && <ProblemMessage problem={problem} />}
        <PasswordField
          label={t('app:password.current')}
          value={current}
          onChange={(event) => setCurrent(event.target.value)}
          autoComplete="current-password"
          error={errors.currentPassword}
        />
        <PasswordField
          label={t('app:password.new')}
          value={next}
          onChange={(event) => setNext(event.target.value)}
          autoComplete="new-password"
          error={errors.newPassword}
        />
        <PasswordField
          label={t('app:password.repeat')}
          value={repeat}
          onChange={(event) => setRepeat(event.target.value)}
          autoComplete="new-password"
          error={mismatch ? t('app:password.mismatch') : undefined}
        />
        <div className="ui-row">
          <Button type="submit" variant="primary" busy={busy} disabled={!current || !next || !repeat}>
            {t('app:password.submit')}
          </Button>
        </div>
      </form>
    </div>
  );
}
