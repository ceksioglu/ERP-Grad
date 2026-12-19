import { useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { Link, NavLink, Outlet } from 'react-router';
import { useSession } from '@/shared/api/session';
import { languages, setLanguage, type Language } from '@/shared/i18n';
import { setTheme, useTheme } from '@/shared/theme';
import { Button } from '@/shared/ui';
import { menuFor } from './modules';

/** The frame around every page: the header with language, theme and account, the menu, and the page. */
export function Layout() {
  const { t, i18n } = useTranslation();
  const session = useSession();
  const queryClient = useQueryClient();
  const theme = useTheme();
  const user = session.user!;
  const sections = menuFor(user.roles);

  async function changeLanguage(language: Language) {
    await setLanguage(language);
    // Labels and messages come from the API in the request's language: read everything again.
    await queryClient.invalidateQueries();
  }

  return (
    <div className="app">
      <header className="app-header">
        <Link to="/" className="app-brand">
          {t('app:name')}
        </Link>
        <div className="app-header__tools">
          <label className="app-language">
            <span className="visually-hidden">{t('app:header.language')}</span>
            <select
              className="ui-input"
              value={i18n.language}
              onChange={(event) => void changeLanguage(event.target.value as Language)}
            >
              {languages.map((language) => (
                <option key={language} value={language}>
                  {t(`app:languages.${language}`)}
                </option>
              ))}
            </select>
          </label>
          <Button
            variant="ghost"
            aria-pressed={theme === 'dark'}
            onClick={() => setTheme(theme === 'dark' ? 'light' : 'dark')}
          >
            {t('app:header.dark')}
          </Button>
          <span className="app-user">
            <strong>{user.employeeName}</strong>
            <span>{user.roles.join(', ')}</span>
          </span>
          <Link to="/account/password">{t('app:header.changePassword')}</Link>
          <Button onClick={() => session.signOut()}>{t('app:header.signOut')}</Button>
        </div>
      </header>
      <div className="app-body">
        <nav className="app-nav" aria-label={t('app:header.menu')}>
          {sections.map(({ module, entries }) => (
            <section key={module.id}>
              <h2>{t(`${module.id}:${module.title}`)}</h2>
              <ul>
                {entries.map((entry) => (
                  <li key={entry.to}>
                    <NavLink to={entry.to}>{t(`${module.id}:${entry.label}`)}</NavLink>
                  </li>
                ))}
              </ul>
            </section>
          ))}
        </nav>
        <main className="app-main">
          <Outlet />
        </main>
      </div>
    </div>
  );
}
