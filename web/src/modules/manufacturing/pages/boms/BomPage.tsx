import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { ConfirmButton, PageHeader, QueryView, SaveBar, StatusBadge } from '@/shared/ui';
import { useLineSaves } from '../../line-saves';
import { EmployeeName } from '../orders/EmployeeName';
import { useManufacturableItems } from '../plans/queries';
import { BomForm } from './BomForm';
import { BomLines, type EditingBomLine } from './BomLines';
import { BomRevisions } from './BomRevisions';
import { bomKeys, useBom } from './queries';
import { bomValues, revisionName, revisionTone, useInEffect, type Bom, type BomRequest } from './values';

/**
 * One BOM revision, top to bottom: what it makes and when, its components, and the item's other revisions.
 * Production changes drafts and approves them; an approved BOM changes through a new revision, a copy that starts
 * as a draft (MFG-4).
 */
export function BomPage() {
  const id = Number(useParams().id);
  const bom = useBom(id);
  // Keyed: moving to another revision starts that page afresh, with none of this one's dialogs or messages.
  return (
    <QueryView query={bom}>
      {(details) => <BomView key={details.bomId} bom={details} reloading={bom.fetchStatus !== 'idle'} />}
    </QueryView>
  );
}

/** `reloading`: the BOM is being read again, or waits for a connection to do so. Nothing is sent until it's current. */
function BomView({ bom, reloading }: { bom: Bom; reloading: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const inEffect = useInEffect();
  const navigate = useNavigate();
  const canWrite = useCan('Write.Manufacturing');
  const items = useManufacturableItems();
  const id = bom.bomId;
  const isDraft = bom.status === 'DRAFT';
  const name = revisionName(bom);
  const refresh = [bomKeys.all];
  const edit = useSave({ id: `manufacturing.bom.${id}.edit`, refresh });
  const status = useSave({ id: `manufacturing.bom.${id}.status`, refresh });
  const revision = useSave({
    id: `manufacturing.bom.${id}.revision`,
    refresh,
    onSaved: (created: { bomId: number }) => void navigate(`../${created.bomId}`),
  });
  const remove = useSave({
    id: `manufacturing.bom.${id}.delete`,
    refresh: [bomKeys.lists()],
    onSaved: () => void navigate('..', { replace: true }),
  });
  const lines = useLineSaves<EditingBomLine>(
    { save: `manufacturing.bom.${id}.line`, remove: `manufacturing.bom.${id}.line-remove` },
    refresh,
  );
  const busy = edit.locked || status.locked || revision.locked || remove.locked;
  // Approving makes the components final, so it waits until every change is settled and what's shown is current.
  const unsettled = busy || lines.locked || reloading;
  const pendingEdit = edit.pending?.body as BomRequest | undefined;
  const unit = items.data?.items.find((item) => item.itemId === bom.itemId)?.unitLabel;

  const actions = canWrite && (
    <>
      {isDraft && (
        <ConfirmButton
          variant="danger"
          disabled={unsettled}
          busy={remove.status === 'saving'}
          title={t('manufacturing:boms.deleteTitle', { name })}
          message={t('manufacturing:boms.deleteMessage')}
          onConfirm={() => void remove.save(saveRequest('delete', '/api/boms/{id}', { params: { path: { id } } }))}
        >
          {t('manufacturing:boms.delete')}
        </ConfirmButton>
      )}
      {isDraft && (
        <ConfirmButton
          variant="primary"
          confirmVariant="primary"
          disabled={unsettled}
          busy={status.status === 'saving'}
          title={t('manufacturing:boms.approveTitle', { name })}
          message={t('manufacturing:boms.approveMessage')}
          onConfirm={() =>
            void status.save(saveRequest('post', '/api/boms/{id}/approve', { params: { path: { id } } }))
          }
        >
          {t('manufacturing:boms.approve')}
        </ConfirmButton>
      )}
      {bom.status === 'APPROVED' && (
        <ConfirmButton
          disabled={unsettled}
          busy={status.status === 'saving'}
          title={t('manufacturing:boms.obsoleteTitle', { name })}
          message={t('manufacturing:boms.obsoleteMessage')}
          onConfirm={() =>
            void status.save(saveRequest('post', '/api/boms/{id}/obsolete', { params: { path: { id } } }))
          }
        >
          {t('manufacturing:boms.obsolete')}
        </ConfirmButton>
      )}
      {!isDraft && (
        <ConfirmButton
          variant="primary"
          confirmVariant="primary"
          disabled={unsettled}
          busy={revision.status === 'saving'}
          title={t('manufacturing:boms.revisionTitle', { item: bom.itemCode })}
          message={t('manufacturing:boms.revisionMessage', { name })}
          onConfirm={() =>
            void revision.save(
              saveRequest('post', '/api/boms/{id}/revisions', {
                params: { path: { id } },
                body: { effectiveFrom: null, effectiveTo: null },
              }),
            )
          }
        >
          {t('manufacturing:boms.newRevision')}
        </ConfirmButton>
      )}
    </>
  );

  const editable = canWrite && isDraft;
  return (
    <div className="ui-stack">
      <PageHeader
        title={`${name} · ${bom.itemName}`}
        description={<StatusBadge label={bom.statusLabel} tone={revisionTone(bom.status)} />}
        back=".."
        actions={actions}
      />
      {status.status !== 'idle' && <SaveBar save={status} />}
      {revision.status !== 'idle' && <SaveBar save={revision} />}
      {remove.status !== 'idle' && <SaveBar save={remove} />}
      <dl className="ui-card ui-details">
        <dt>{t('manufacturing:boms.fields.item')}</dt>
        <dd>{`${bom.itemCode} – ${bom.itemName}`}</dd>
        <dt>{t('manufacturing:boms.fields.revision')}</dt>
        <dd>{bom.revision}</dd>
        {!editable && (
          <>
            <dt>{t('manufacturing:boms.fields.baseQuantity')}</dt>
            <dd>{format.quantity(bom.baseQuantity, unit)}</dd>
            <dt>{t('manufacturing:boms.fields.inEffect')}</dt>
            <dd>{inEffect(bom.effectiveFrom, bom.effectiveTo)}</dd>
          </>
        )}
        {bom.approvedBy != null && (
          <>
            <dt>{t('manufacturing:boms.fields.approvedBy')}</dt>
            <dd>
              <EmployeeName id={bom.approvedBy} />
            </dd>
          </>
        )}
      </dl>
      {editable && (
        <BomForm
          initial={bomValues({ ...bom, ...pendingEdit }, format)}
          save={edit}
          blocked={busy}
          reloading={reloading}
          submitLabel={t('shared:actions.save')}
          onSubmit={({ baseQuantity, effectiveFrom, effectiveTo }) =>
            void edit.save(
              saveRequest('put', '/api/boms/{id}', {
                params: { path: { id } },
                body: { baseQuantity: baseQuantity!, effectiveFrom, effectiveTo },
              }),
            )
          }
        />
      )}
      <BomLines bom={bom} editable={editable} busy={busy || reloading} saves={lines} />
      <BomRevisions bom={bom} />
    </div>
  );
}
