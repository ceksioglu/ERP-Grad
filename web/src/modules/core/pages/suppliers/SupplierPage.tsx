import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { saveRequest } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { ConfirmButton, PageHeader, QueryView, SaveBar, StatusBadge } from '@/shared/ui';
import { useRecordSaves } from '../record-saves';
import { SupplierForm } from './SupplierForm';
import { supplierKeys, useSupplier } from './queries';
import { formValues, type Supplier, type SupplierRequest } from './values';

/** One supplier: its fields, which Purchasing and Admins can change, and retiring it or bringing it back. */
export function SupplierPage() {
  const id = Number(useParams().id);
  const supplier = useSupplier(id);
  return (
    <QueryView query={supplier}>
      {(details) => <SupplierDetails details={details} reloading={supplier.fetchStatus !== 'idle'} />}
    </QueryView>
  );
}

function SupplierDetails({ details, reloading }: { details: Supplier; reloading: boolean }) {
  const { t } = useTranslation();
  const canWrite = useCan('Write.Purchasing');
  const id = details.supplierId;
  const { edit, active, busy } = useRecordSaves(`supplier.${id}`, [supplierKeys.all], reloading);
  const pendingEdit = edit.pending?.body as SupplierRequest | undefined;
  const action = details.isActive ? 'deactivate' : 'activate';

  const actions = canWrite && (
    <ConfirmButton
      variant={details.isActive ? 'danger' : 'secondary'}
      confirmVariant={details.isActive ? 'danger' : 'primary'}
      disabled={busy}
      busy={active.status === 'saving'}
      title={t(`core:suppliers.${action}Title`, { code: details.supplierCode })}
      message={t(`core:suppliers.${action}Message`)}
      onConfirm={() =>
        void active.save(
          saveRequest('post', details.isActive ? '/api/suppliers/{id}/deactivate' : '/api/suppliers/{id}/activate', {
            params: { path: { id } },
          }),
        )
      }
    >
      {t(`core:suppliers.${action}`)}
    </ConfirmButton>
  );

  return (
    <div className="ui-stack">
      <PageHeader
        title={`${details.supplierCode} · ${details.supplierName}`}
        description={
          <StatusBadge label={t(`shared:active.${details.isActive}`)} tone={details.isActive ? 'success' : 'neutral'} />
        }
        back=".."
        actions={actions}
      />
      {active.status !== 'idle' && <SaveBar save={active} />}
      {canWrite ? (
        <SupplierForm
          initial={formValues(pendingEdit ?? details)}
          saved={details}
          save={edit}
          blocked={busy}
          submitLabel={t('shared:actions.save')}
          onSubmit={(body) =>
            void edit.save(saveRequest('put', '/api/suppliers/{id}', { params: { path: { id } }, body }))
          }
        />
      ) : (
        <dl className="ui-card ui-details">
          <dt>{t('core:taxNumber.label')}</dt>
          <dd>{details.taxNumber}</dd>
          <dt>{t('core:contact.taxOffice')}</dt>
          <dd>{details.taxOffice}</dd>
          <dt>{t('core:suppliers.fields.paymentTermsDays')}</dt>
          <dd>{details.paymentTermsDays == null ? '' : t('core:days', { count: details.paymentTermsDays })}</dd>
          <dt>{t('core:contact.contactPerson')}</dt>
          <dd>{details.contactPerson}</dd>
          <dt>{t('core:contact.email')}</dt>
          <dd>{details.email}</dd>
          <dt>{t('core:contact.phone')}</dt>
          <dd>{details.phone}</dd>
          <dt>{t('core:contact.city')}</dt>
          <dd>{details.city}</dd>
          <dt>{t('core:contact.address')}</dt>
          <dd>{details.address}</dd>
        </dl>
      )}
    </div>
  );
}
