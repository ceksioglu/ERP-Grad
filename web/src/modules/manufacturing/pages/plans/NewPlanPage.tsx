import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { PageHeader } from '@/shared/ui';
import { PlanForm } from './PlanForm';
import { planKeys } from './queries';
import { planValues, type PlanRequest } from './values';

/** A new draft plan; then its page opens, to add the lines. */
export function NewPlanPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const canWrite = useCan('Write.Manufacturing');
  const save = useSave({
    id: 'manufacturing.plan.new',
    refresh: [planKeys.lists()],
    onSaved: (created: { planId: number }) => void navigate(`../${created.planId}`, { replace: true }),
  });

  if (!canWrite) return <Navigate to=".." replace />;
  return (
    <div className="ui-stack">
      <PageHeader
        title={t('manufacturing:plans.newTitle')}
        description={t('manufacturing:plans.newDescription')}
        back=".."
      />
      <PlanForm
        initial={planValues(save.pending?.body as PlanRequest | undefined)}
        save={save}
        submitLabel={t('manufacturing:plans.create')}
        onSubmit={(body) => void save.save(saveRequest('post', '/api/production-plans', { body }))}
      />
    </div>
  );
}
