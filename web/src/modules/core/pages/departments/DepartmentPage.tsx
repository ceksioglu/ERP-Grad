import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { ConfirmButton, PageHeader, QueryView, SaveBar, StatusBadge } from '@/shared/ui';
import { DepartmentForm } from './DepartmentForm';
import { departmentKeys, useDepartment } from './queries';
import { formValues, type Department, type DepartmentRequest } from './values';

/** One department: its fields, which Admins can change, and closing it or bringing it back. */
export function DepartmentPage() {
  const id = Number(useParams().id);
  const department = useDepartment(id);
  return <QueryView query={department}>{(details) => <DepartmentDetails key={id} details={details} />}</QueryView>;
}

function DepartmentDetails({ details }: { details: Department }) {
  const { t } = useTranslation();
  const canWrite = useCan('Admin');
  const id = details.departmentId;
  const refresh = [departmentKeys.all];
  const edit = useSave({ id: `core.department.${id}.edit`, refresh });
  const active = useSave({ id: `core.department.${id}.active`, refresh });
  const pendingEdit = edit.pending?.body as DepartmentRequest | undefined;
  const action = details.isActive ? 'deactivate' : 'activate';

  const actions = canWrite && (
    <ConfirmButton
      variant={details.isActive ? 'danger' : 'secondary'}
      confirmVariant={details.isActive ? 'danger' : 'primary'}
      disabled={active.locked || edit.locked}
      busy={active.status === 'saving'}
      title={t(`core:departments.${action}Title`, { code: details.departmentCode })}
      message={t(`core:departments.${action}Message`)}
      onConfirm={() =>
        void active.save(
          saveRequest(
            'post',
            details.isActive ? '/api/departments/{id}/deactivate' : '/api/departments/{id}/activate',
            { params: { path: { id } } },
          ),
        )
      }
    >
      {t(`core:departments.${action}`)}
    </ConfirmButton>
  );

  return (
    <div className="ui-stack">
      <PageHeader
        title={`${details.departmentCode} · ${details.departmentName}`}
        description={
          <StatusBadge label={t(`shared:active.${details.isActive}`)} tone={details.isActive ? 'success' : 'neutral'} />
        }
        back=".."
        actions={actions}
      />
      {active.status !== 'idle' && <SaveBar save={active} />}
      {canWrite ? (
        <DepartmentForm
          initial={formValues(pendingEdit ?? details)}
          departmentId={id}
          save={edit}
          submitLabel={t('shared:actions.save')}
          onSubmit={(body) =>
            void edit.save(saveRequest('put', '/api/departments/{id}', { params: { path: { id } }, body }))
          }
        />
      ) : (
        <dl className="ui-card ui-details">
          <dt>{t('core:departments.fields.parent')}</dt>
          <dd>
            {details.parentDepartmentId != null && (
              <Link to={`../${details.parentDepartmentId}`}>{details.parentDepartmentCode}</Link>
            )}
          </dd>
          <dt>{t('core:departments.fields.location')}</dt>
          <dd>{details.location}</dd>
          <dt>{t('core:departments.fields.description')}</dt>
          <dd>{details.description}</dd>
        </dl>
      )}
    </div>
  );
}
