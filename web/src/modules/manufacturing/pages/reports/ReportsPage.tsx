import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { PageHeader } from '@/shared/ui';

const reports = ['lateOrders', 'weeklyProduction', 'productionReceipts'] as const;
const paths: Record<(typeof reports)[number], string> = {
  lateOrders: 'late-orders',
  weeklyProduction: 'weekly-production',
  productionReceipts: 'production-receipts',
};

/** The production reports. Each one runs the same SQL file as psql does, in database/reports/p2m. */
export function ReportsPage() {
  const { t } = useTranslation();
  return (
    <div className="ui-stack">
      <PageHeader title={t('manufacturing:reports.title')} description={t('manufacturing:reports.description')} />
      {reports.map((report) => (
        <section key={report} className="ui-card ui-stack">
          <h2>
            <Link to={paths[report]}>{t(`manufacturing:reports.${report}.title`)}</Link>
          </h2>
          <p>{t(`manufacturing:reports.${report}.description`)}</p>
        </section>
      ))}
    </div>
  );
}
