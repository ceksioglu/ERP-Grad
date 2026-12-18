import { useTranslation } from 'react-i18next';
import { Navigate, useLocation } from 'react-router';
import { useSession } from '@/shared/api/session';
import { Button, Message } from '@/shared/ui';
import { Layout } from './Layout';

/**
 * Pages behind the sign-in. Signed out, it goes to the sign-in page and comes back here afterwards. Each user gets a
 * fresh layout (key), so nothing on screen survives from the previous user.
 */
export function RequireSession() {
  const { t } = useTranslation();
  const session = useSession();
  const location = useLocation();

  if (session.status === 'checking') {
    return (
      <p className="ui-state" role="status">
        {t('app:session.checking')}
      </p>
    );
  }
  if (session.status === 'unreachable') {
    return (
      <main className="app-centered">
        <Message tone="danger" action={<Button onClick={session.recheck}>{t('shared:actions.retry')}</Button>}>
          {t('app:session.unreachable')}
        </Message>
      </main>
    );
  }
  if (session.status === 'signedOut' || !session.user) {
    const returnTo = encodeURIComponent(location.pathname + location.search);
    return <Navigate to={`/sign-in?returnTo=${returnTo}`} replace />;
  }
  return <Layout key={session.user.userId} />;
}
