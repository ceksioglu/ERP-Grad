import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { PageHeader } from '@/shared/ui';
import { LocationForm } from './LocationForm';
import { locationKeys } from './queries';
import { formValues, type LocationRequest } from './values';

/** A new stock location. After a reload with a save pending, the form comes back with what was being sent. */
export function NewLocationPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const canWrite = useCan('Admin');
  const save = useSave({
    id: 'core.location.new',
    refresh: [locationKeys.all],
    onSaved: (created: { locationId: number }) => void navigate(`../${created.locationId}`, { replace: true }),
  });

  if (!canWrite) return <Navigate to=".." replace />;
  return (
    <div className="ui-stack">
      <PageHeader title={t('core:locations.newTitle')} back=".." />
      <LocationForm
        initial={formValues(save.pending?.body as LocationRequest | undefined)}
        save={save}
        submitLabel={t('core:locations.create')}
        onSubmit={(body) => void save.save(saveRequest('post', '/api/stock-locations', { body }))}
      />
    </div>
  );
}
