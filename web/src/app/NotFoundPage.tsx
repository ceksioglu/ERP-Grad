import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { PageHeader } from '@/shared/ui';

export function NotFoundPage() {
  const { t } = useTranslation();
  return (
    <div className="ui-stack">
      <PageHeader title={t('app:notFound.title')} description={t('app:notFound.message')} />
      <p>
        <Link to="/">{t('app:notFound.home')}</Link>
      </p>
    </div>
  );
}
