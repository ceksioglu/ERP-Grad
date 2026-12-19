import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useSession } from '@/shared/api/session';
import { PageHeader } from '@/shared/ui';
import { menuFor } from './modules';

/** The start page: the signed-in user's screens. */
export function HomePage() {
  const { t } = useTranslation();
  const user = useSession().user!;
  const sections = menuFor(user.roles);
  return (
    <div className="ui-stack">
      <PageHeader
        title={t('app:home.title', { name: user.employeeName })}
        description={t('app:home.roles', { roles: user.roles.join(', ') })}
      />
      {sections.length === 0 && <p className="ui-state">{t('app:home.noMenu')}</p>}
      <div className="app-home">
        {sections.map(({ module, entries }) => (
          <section key={module.id} className="ui-card">
            <h2>{t(`${module.id}:${module.title}`)}</h2>
            <ul>
              {entries.map((entry) => (
                <li key={entry.to}>
                  <Link to={entry.to}>{t(`${module.id}:${entry.label}`)}</Link>
                </li>
              ))}
            </ul>
          </section>
        ))}
      </div>
    </div>
  );
}
