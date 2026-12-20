import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { PageHeader } from '@/shared/ui';
import { DepartmentForm } from './DepartmentForm';
import { departmentKeys } from './queries';
import { formValues, type DepartmentRequest } from './values';

/** A new department. After a reload with a save pending, the form comes back with what was being sent. */
export function NewDepartmentPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const canWrite = useCan('Admin');
  const save = useSave({
    id: 'core.department.new',
    refresh: [departmentKeys.all],
    onSaved: (created: { departmentId: number }) => void navigate(`../${created.departmentId}`, { replace: true }),
  });

  if (!canWrite) return <Navigate to=".." replace />;
  return (
    <div className="ui-stack">
      <PageHeader title={t('core:departments.newTitle')} back=".." />
      <DepartmentForm
        initial={formValues(save.pending?.body as DepartmentRequest | undefined)}
        save={save}
        submitLabel={t('core:departments.create')}
        onSubmit={(body) => void save.save(saveRequest('post', '/api/departments', { body }))}
      />
    </div>
  );
}
