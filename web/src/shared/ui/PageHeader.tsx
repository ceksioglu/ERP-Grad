import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';

/** A page's title, with an optional link back, a line of description and its actions on the right. */
export function PageHeader({
  title,
  description,
  back,
  actions,
}: {
  title: ReactNode;
  description?: ReactNode;
  /** Where "Back" goes: usually the list. */
  back?: string;
  actions?: ReactNode;
}) {
  const { t } = useTranslation();
  return (
    <header className="ui-page-header">
      <div>
        {back && (
          <Link className="ui-page-header__back" to={back}>
            ← {t('shared:actions.back')}
          </Link>
        )}
        <h1>{title}</h1>
        {description && <p>{description}</p>}
      </div>
      {actions && <div className="ui-row">{actions}</div>}
    </header>
  );
}
