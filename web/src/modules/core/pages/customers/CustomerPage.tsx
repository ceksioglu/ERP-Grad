import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { saveRequest } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { ConfirmButton, PageHeader, QueryView, SaveBar, StatusBadge } from '@/shared/ui';
import { useRecordSaves } from '../record-saves';
import { CustomerForm } from './CustomerForm';
import { customerKeys, useCustomer } from './queries';
import { formValues, type Customer, type CustomerRequest } from './values';

/** One customer: its fields, which Sales and Admins can change, and retiring it or bringing it back. */
export function CustomerPage() {
  const id = Number(useParams().id);
  const customer = useCustomer(id);
  return (
    <QueryView query={customer}>
      {(details) => <CustomerDetails details={details} reloading={customer.fetchStatus !== 'idle'} />}
    </QueryView>
  );
}

function CustomerDetails({ details, reloading }: { details: Customer; reloading: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Sales');
  const id = details.customerId;
  const { edit, active, busy } = useRecordSaves(`customer.${id}`, [customerKeys.all], reloading);
  const pendingEdit = edit.pending?.body as CustomerRequest | undefined;
  const action = details.isActive ? 'deactivate' : 'activate';

  const actions = canWrite && (
    <ConfirmButton
      variant={details.isActive ? 'danger' : 'secondary'}
      confirmVariant={details.isActive ? 'danger' : 'primary'}
      disabled={busy}
      busy={active.status === 'saving'}
      title={t(`core:customers.${action}Title`, { code: details.customerCode })}
      message={t(`core:customers.${action}Message`)}
      onConfirm={() =>
        void active.save(
          saveRequest('post', details.isActive ? '/api/customers/{id}/deactivate' : '/api/customers/{id}/activate', {
            params: { path: { id } },
          }),
        )
      }
    >
      {t(`core:customers.${action}`)}
    </ConfirmButton>
  );

  return (
    <div className="ui-stack">
      <PageHeader
        title={`${details.customerCode} · ${details.customerName}`}
        description={
          <span className="ui-row">
            <StatusBadge
              label={t(`shared:active.${details.isActive}`)}
              tone={details.isActive ? 'success' : 'neutral'}
            />
            {t('core:addedOn', { date: format.date(details.createdOn) })}
          </span>
        }
        back=".."
        actions={actions}
      />
      {active.status !== 'idle' && <SaveBar save={active} />}
      {canWrite ? (
        <CustomerForm
          initial={formValues(pendingEdit ?? details)}
          saved={details}
          save={edit}
          blocked={busy}
          submitLabel={t('shared:actions.save')}
          onSubmit={(body) =>
            void edit.save(saveRequest('put', '/api/customers/{id}', { params: { path: { id } }, body }))
          }
        />
      ) : (
        <dl className="ui-card ui-details">
          <dt>{t('core:customers.fields.type')}</dt>
          <dd>{details.customerTypeLabel}</dd>
          <dt>{t('core:taxNumber.label')}</dt>
          <dd>{details.taxNumber}</dd>
          <dt>{t('core:contact.taxOffice')}</dt>
          <dd>{details.taxOffice}</dd>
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
