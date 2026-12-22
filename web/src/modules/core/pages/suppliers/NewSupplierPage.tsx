import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { PageHeader } from '@/shared/ui';
import { SupplierForm } from './SupplierForm';
import { supplierKeys } from './queries';
import { formValues, type SupplierRequest } from './values';

/** A new supplier; the API gives it the next number. After a reload with a save pending, the form comes back. */
export function NewSupplierPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const canWrite = useCan('Write.Purchasing');
  const save = useSave({
    id: 'core.supplier.new',
    refresh: [supplierKeys.all],
    onSaved: (created: { supplierId: number }) => void navigate(`../${created.supplierId}`, { replace: true }),
  });

  if (!canWrite) return <Navigate to=".." replace />;
  return (
    <div className="ui-stack">
      <PageHeader title={t('core:suppliers.newTitle')} description={t('core:suppliers.numbered')} back=".." />
      <SupplierForm
        initial={formValues(save.pending?.body as SupplierRequest | undefined)}
        save={save}
        submitLabel={t('core:suppliers.create')}
        onSubmit={(body) => void save.save(saveRequest('post', '/api/suppliers', { body }))}
      />
    </div>
  );
}
