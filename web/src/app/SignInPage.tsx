import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate, useSearchParams } from 'react-router';
import type { Problem } from '@/shared/api/problems';
import { useSession } from '@/shared/api/session';
import { Button, Message, PasswordField, ProblemMessage, TextField } from '@/shared/ui';

/** Only addresses inside the app: never another site. */
function safeReturn(value: string | null): string {
  return value && value.startsWith('/') && !value.startsWith('//') && !value.startsWith('/sign-in') ? value : '/';
}

export function SignInPage() {
  const { t } = useTranslation();
  const session = useSession();
  const [search] = useSearchParams();
  const [userName, setUserName] = useState('');
  const [password, setPassword] = useState('');
  const [problem, setProblem] = useState<Problem | null>(null);
  const [busy, setBusy] = useState(false);

  if (session.status === 'signedIn') return <Navigate to={safeReturn(search.get('returnTo'))} replace />;

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    const refused = await session.signIn(userName.trim(), password);
    setBusy(false);
    setProblem(refused);
    if (refused) setPassword('');
  }

  const checking = busy || session.status === 'checking';
  return (
    <main className="app-centered">
      <form className="ui-card ui-stack app-sign-in" onSubmit={submit}>
        <h1>{t('app:name')}</h1>
        {session.reason && session.reason !== 'signedOut' && !problem && (
          <Message tone="info">{t(`app:signIn.${session.reason}`)}</Message>
        )}
        {problem && <ProblemMessage problem={problem} />}
        <TextField
          label={t('app:signIn.userName')}
          value={userName}
          onChange={(event) => setUserName(event.target.value)}
          autoComplete="username"
          autoFocus
          required
        />
        <PasswordField
          label={t('app:signIn.password')}
          value={password}
          onChange={(event) => setPassword(event.target.value)}
          autoComplete="current-password"
          required
        />
        <Button type="submit" variant="primary" busy={checking} disabled={!userName.trim() || !password}>
          {t('app:signIn.submit')}
        </Button>
      </form>
    </main>
  );
}
