import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { PageHeader } from '@/shared/ui';
import { CustomerForm } from './CustomerForm';
import { customerKeys } from './queries';
import { formValues, type CustomerRequest } from './values';

/** A new customer; the API gives it the next number. After a reload with a save pending, the form comes back. */
export function NewCustomerPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const canWrite = useCan('Write.Sales');
  const save = useSave({
    id: 'core.customer.new',
    refresh: [customerKeys.all],
    onSaved: (created: { customerId: number }) => void navigate(`../${created.customerId}`, { replace: true }),
  });

  if (!canWrite) return <Navigate to=".." replace />;
  return (
    <div className="ui-stack">
      <PageHeader title={t('core:customers.newTitle')} description={t('core:customers.numbered')} back=".." />
      <CustomerForm
        initial={formValues(save.pending?.body as CustomerRequest | undefined)}
        save={save}
        submitLabel={t('core:customers.create')}
        onSubmit={(body) => void save.save(saveRequest('post', '/api/customers', { body }))}
      />
    </div>
  );
}
