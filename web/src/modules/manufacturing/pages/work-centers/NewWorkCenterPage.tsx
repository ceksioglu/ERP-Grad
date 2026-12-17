import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { PageHeader } from '@/shared/ui';
import { workCenterKeys } from './queries';
import { formValues, type WorkCenterRequest } from './values';
import { WorkCenterForm } from './WorkCenterForm';

/** A new work centre. After a reload with a save pending, the form comes back with what was being sent. */
export function NewWorkCenterPage() {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const canWrite = useCan('Write.Manufacturing');
  const save = useSave({
    id: 'manufacturing.work-center.new',
    refresh: [workCenterKeys.all],
    onSaved: (created: { workCenterId: number }) => void navigate(`../${created.workCenterId}`, { replace: true }),
  });

  if (!canWrite) return <Navigate to=".." replace />;
  return (
    <div className="ui-stack">
      <PageHeader title={t('manufacturing:workCenters.newTitle')} back=".." />
      <WorkCenterForm
        initial={formValues(save.pending?.body as WorkCenterRequest | undefined, format)}
        save={save}
        submitLabel={t('manufacturing:workCenters.create')}
        onSubmit={(body) => void save.save(saveRequest('post', '/api/work-centers', { body }))}
      />
    </div>
  );
}
