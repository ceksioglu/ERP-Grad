import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { saveRequest } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { ConfirmButton, PageHeader, QueryView, SaveBar, StatusBadge } from '@/shared/ui';
import { useRecordSaves } from '../record-saves';
import { ItemForm } from './ItemForm';
import { itemKeys, useItem } from './queries';
import { formValues, itemRoles, type Item, type ItemRequest } from './values';

/** One item: its fields, which Admins can change, and retiring it or bringing it back. */
export function ItemPage() {
  const id = Number(useParams().id);
  const item = useItem(id);
  return (
    <QueryView query={item}>
      {(details) => <ItemDetails details={details} reloading={item.fetchStatus !== 'idle'} />}
    </QueryView>
  );
}

function ItemDetails({ details, reloading }: { details: Item; reloading: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Admin');
  const id = details.itemId;
  const { edit, active, busy } = useRecordSaves(`item.${id}`, [itemKeys.all], reloading);
  const pendingEdit = edit.pending?.body as ItemRequest | undefined;
  const action = details.isActive ? 'deactivate' : 'activate';

  const actions = canWrite && (
    <ConfirmButton
      variant={details.isActive ? 'danger' : 'secondary'}
      confirmVariant={details.isActive ? 'danger' : 'primary'}
      disabled={busy}
      busy={active.status === 'saving'}
      title={t(`core:items.${action}Title`, { code: details.itemCode })}
      message={t(`core:items.${action}Message`)}
      onConfirm={() =>
        void active.save(
          saveRequest('post', details.isActive ? '/api/items/{id}/deactivate' : '/api/items/{id}/activate', {
            params: { path: { id } },
          }),
        )
      }
    >
      {t(`core:items.${action}`)}
    </ConfirmButton>
  );

  const roles = itemRoles.filter((role) => details[role]).map((role) => t(`core:items.roles.${role}`));
  return (
    <div className="ui-stack">
      <PageHeader
        title={`${details.itemCode} · ${details.itemName}`}
        description={
          <StatusBadge label={t(`shared:active.${details.isActive}`)} tone={details.isActive ? 'success' : 'neutral'} />
        }
        back=".."
        actions={actions}
      />
      {active.status !== 'idle' && <SaveBar save={active} />}
      {canWrite ? (
        <ItemForm
          initial={formValues(pendingEdit ?? details, format)}
          save={edit}
          blocked={busy}
          editing
          submitLabel={t('shared:actions.save')}
          onSubmit={(body) => void edit.save(saveRequest('put', '/api/items/{id}', { params: { path: { id } }, body }))}
        />
      ) : (
        <dl className="ui-card ui-details">
          {details.description && (
            <>
              <dt>{t('core:items.fields.description')}</dt>
              <dd>{details.description}</dd>
            </>
          )}
          <dt>{t('core:items.fields.category')}</dt>
          <dd>{details.categoryLabel}</dd>
          <dt>{t('core:items.fields.unit')}</dt>
          <dd>{details.unitLabel}</dd>
          <dt>{t('core:items.fields.roles')}</dt>
          <dd>{roles.join(', ')}</dd>
          <dt>{t('core:items.fields.isSerialized')}</dt>
          <dd>{t(`core:items.yesNo.${details.isSerialized}`)}</dd>
          <dt>{t('core:items.fields.listPrice')}</dt>
          <dd>{format.money(details.listPrice)}</dd>
          <dt>{t('core:items.fields.standardCost')}</dt>
          <dd>{format.money(details.standardCost)}</dd>
          <dt>{t('core:items.fields.reorderLevel')}</dt>
          <dd>{format.quantity(details.reorderLevel, details.unitLabel)}</dd>
          <dt>{t('core:items.fields.leadTimeDays')}</dt>
          <dd>{details.leadTimeDays == null ? '' : t('core:items.days', { count: details.leadTimeDays })}</dd>
        </dl>
      )}
    </div>
  );
}
