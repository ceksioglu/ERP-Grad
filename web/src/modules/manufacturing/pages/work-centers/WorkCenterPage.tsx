import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { ConfirmButton, PageHeader, QueryView, SaveBar, StatusBadge } from '@/shared/ui';
import { useWorkCenter, workCenterKeys } from './queries';
import { formValues, type WorkCenter, type WorkCenterRequest } from './values';
import { WorkCenterForm } from './WorkCenterForm';

/** One work centre: its fields, which Production can change, and retiring it or bringing it back. */
export function WorkCenterPage() {
  const id = Number(useParams().id);
  const workCenter = useWorkCenter(id);
  return <QueryView query={workCenter}>{(details) => <WorkCenterDetails details={details} />}</QueryView>;
}

function WorkCenterDetails({ details }: { details: WorkCenter }) {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Manufacturing');
  const id = details.workCenterId;
  const refresh = [workCenterKeys.all];
  const edit = useSave({ id: `manufacturing.work-center.${id}.edit`, refresh });
  const active = useSave({ id: `manufacturing.work-center.${id}.active`, refresh });
  const pendingEdit = edit.pending?.body as WorkCenterRequest | undefined;

  const actions = canWrite && (
    <ConfirmButton
      variant={details.isActive ? 'danger' : 'secondary'}
      confirmVariant={details.isActive ? 'danger' : 'primary'}
      disabled={active.locked || edit.locked}
      busy={active.status === 'saving'}
      title={t(`manufacturing:workCenters.${details.isActive ? 'deactivate' : 'activate'}Title`, {
        code: details.workCenterCode,
      })}
      message={t(`manufacturing:workCenters.${details.isActive ? 'deactivate' : 'activate'}Message`)}
      onConfirm={() =>
        void active.save(
          saveRequest(
            'post',
            details.isActive ? '/api/work-centers/{id}/deactivate' : '/api/work-centers/{id}/activate',
            {
              params: { path: { id } },
            },
          ),
        )
      }
    >
      {t(`manufacturing:workCenters.${details.isActive ? 'deactivate' : 'activate'}`)}
    </ConfirmButton>
  );

  return (
    <div className="ui-stack">
      <PageHeader
        title={`${details.workCenterCode} · ${details.workCenterName}`}
        description={
          <StatusBadge label={t(`shared:active.${details.isActive}`)} tone={details.isActive ? 'success' : 'neutral'} />
        }
        back=".."
        actions={actions}
      />
      {active.status !== 'idle' && <SaveBar save={active} />}
      {canWrite ? (
        <WorkCenterForm
          initial={formValues(pendingEdit ?? details, format)}
          current={{
            value: String(details.departmentId),
            label: `${details.departmentCode} – ${details.departmentName}`,
          }}
          save={edit}
          submitLabel={t('shared:actions.save')}
          onSubmit={(body) =>
            void edit.save(saveRequest('put', '/api/work-centers/{id}', { params: { path: { id } }, body }))
          }
        />
      ) : (
        <dl className="ui-card ui-details">
          <dt>{t('manufacturing:workCenters.fields.department')}</dt>
          <dd>{`${details.departmentCode} – ${details.departmentName}`}</dd>
          <dt>{t('manufacturing:workCenters.fields.capacity')}</dt>
          <dd>{format.quantity(details.capacityHoursPerDay)}</dd>
          <dt>{t('manufacturing:workCenters.fields.hourlyRate')}</dt>
          <dd>{format.money(details.hourlyRate)}</dd>
        </dl>
      )}
    </div>
  );
}
