import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { ConfirmButton, PageHeader, QueryView, SaveBar, StatusBadge } from '@/shared/ui';
import { LocationForm } from './LocationForm';
import { locationKeys, useLocation } from './queries';
import { formValues, type Location, type LocationRequest } from './values';

/** One stock location: its fields, which Admins can change, and retiring it or bringing it back. */
export function LocationPage() {
  const id = Number(useParams().id);
  const location = useLocation(id);
  return <QueryView query={location}>{(details) => <LocationDetails details={details} />}</QueryView>;
}

function LocationDetails({ details }: { details: Location }) {
  const { t } = useTranslation();
  const canWrite = useCan('Admin');
  const id = details.locationId;
  const refresh = [locationKeys.all];
  const edit = useSave({ id: `core.location.${id}.edit`, refresh });
  const active = useSave({ id: `core.location.${id}.active`, refresh });
  const pendingEdit = edit.pending?.body as LocationRequest | undefined;
  const action = details.isActive ? 'deactivate' : 'activate';

  const actions = canWrite && (
    <ConfirmButton
      variant={details.isActive ? 'danger' : 'secondary'}
      confirmVariant={details.isActive ? 'danger' : 'primary'}
      disabled={active.locked || edit.locked}
      busy={active.status === 'saving'}
      title={t(`core:locations.${action}Title`, { code: details.locationCode })}
      message={t(`core:locations.${action}Message`)}
      onConfirm={() =>
        void active.save(
          saveRequest(
            'post',
            details.isActive ? '/api/stock-locations/{id}/deactivate' : '/api/stock-locations/{id}/activate',
            { params: { path: { id } } },
          ),
        )
      }
    >
      {t(`core:locations.${action}`)}
    </ConfirmButton>
  );

  return (
    <div className="ui-stack">
      <PageHeader
        title={`${details.locationCode} · ${details.locationName}`}
        description={
          <StatusBadge label={t(`shared:active.${details.isActive}`)} tone={details.isActive ? 'success' : 'neutral'} />
        }
        back=".."
        actions={actions}
      />
      {active.status !== 'idle' && <SaveBar save={active} />}
      {canWrite ? (
        <LocationForm
          initial={formValues(pendingEdit ?? details)}
          save={edit}
          submitLabel={t('shared:actions.save')}
          onSubmit={(body) =>
            void edit.save(saveRequest('put', '/api/stock-locations/{id}', { params: { path: { id } }, body }))
          }
        />
      ) : (
        <dl className="ui-card ui-details">
          <dt>{t('core:locations.fields.type')}</dt>
          <dd>{details.locationTypeLabel}</dd>
        </dl>
      )}
    </div>
  );
}
