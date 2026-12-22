import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { ConfirmButton, PageHeader, QueryView, SaveBar, StatusBadge } from '@/shared/ui';
import { useLineSaves } from '../../line-saves';
import { revisionName, revisionTone } from '../boms/values';
import { routingKeys, useRouting } from './queries';
import { RoutingOperations, type EditingOperation } from './RoutingOperations';
import { RoutingRevisions } from './RoutingRevisions';
import type { Routing } from './values';

/**
 * One routing revision: the item, its steps in order, and the item's other revisions. Production changes drafts and
 * approves them; an approved routing changes through a new revision, a copy that starts as a draft. An item has at
 * most one approved routing.
 */
export function RoutingPage() {
  const id = Number(useParams().id);
  const routing = useRouting(id);
  // Keyed: moving to another revision starts that page afresh, with none of this one's dialogs or messages.
  return (
    <QueryView query={routing}>
      {(details) => (
        <RoutingView key={details.routingId} routing={details} reloading={routing.fetchStatus !== 'idle'} />
      )}
    </QueryView>
  );
}

/** `reloading`: the routing is being read again, or waits for a connection to do so. Nothing is sent until it's current. */
function RoutingView({ routing, reloading }: { routing: Routing; reloading: boolean }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const canWrite = useCan('Write.Manufacturing');
  const id = routing.routingId;
  const isDraft = routing.status === 'DRAFT';
  const name = revisionName(routing);
  const refresh = [routingKeys.all];
  const status = useSave({ id: `manufacturing.routing.${id}.status`, refresh });
  const revision = useSave({
    id: `manufacturing.routing.${id}.revision`,
    refresh,
    onSaved: (created: { routingId: number }) => void navigate(`../${created.routingId}`),
  });
  const remove = useSave({
    id: `manufacturing.routing.${id}.delete`,
    refresh: [routingKeys.lists()],
    onSaved: () => void navigate('..', { replace: true }),
  });
  const steps = useLineSaves<EditingOperation>(
    { save: `manufacturing.routing.${id}.operation`, remove: `manufacturing.routing.${id}.operation-remove` },
    refresh,
  );
  const busy = status.locked || revision.locked || remove.locked;
  // Approving makes the steps final, so it waits until every change is settled and what's shown is current.
  const unsettled = busy || steps.locked || reloading;

  const actions = canWrite && (
    <>
      {isDraft && (
        <ConfirmButton
          variant="danger"
          disabled={unsettled}
          busy={remove.status === 'saving'}
          title={t('manufacturing:routings.deleteTitle', { name })}
          message={t('manufacturing:routings.deleteMessage')}
          onConfirm={() => void remove.save(saveRequest('delete', '/api/routings/{id}', { params: { path: { id } } }))}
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
          title={t('manufacturing:routings.approveTitle', { name })}
          message={t('manufacturing:routings.approveMessage')}
          onConfirm={() =>
            void status.save(saveRequest('post', '/api/routings/{id}/approve', { params: { path: { id } } }))
          }
        >
          {t('manufacturing:boms.approve')}
        </ConfirmButton>
      )}
      {routing.status === 'APPROVED' && (
        <ConfirmButton
          disabled={unsettled}
          busy={status.status === 'saving'}
          title={t('manufacturing:routings.obsoleteTitle', { name })}
          message={t('manufacturing:routings.obsoleteMessage')}
          onConfirm={() =>
            void status.save(saveRequest('post', '/api/routings/{id}/obsolete', { params: { path: { id } } }))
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
          title={t('manufacturing:routings.revisionTitle', { item: routing.itemCode })}
          message={t('manufacturing:routings.revisionMessage', { name })}
          onConfirm={() =>
            void revision.save(saveRequest('post', '/api/routings/{id}/revisions', { params: { path: { id } } }))
          }
        >
          {t('manufacturing:boms.newRevision')}
        </ConfirmButton>
      )}
    </>
  );

  return (
    <div className="ui-stack">
      <PageHeader
        title={`${name} · ${routing.itemName}`}
        description={<StatusBadge label={routing.statusLabel} tone={revisionTone(routing.status)} />}
        back=".."
        actions={actions}
      />
      {status.status !== 'idle' && <SaveBar save={status} />}
      {revision.status !== 'idle' && <SaveBar save={revision} />}
      {remove.status !== 'idle' && <SaveBar save={remove} />}
      <dl className="ui-card ui-details">
        <dt>{t('manufacturing:routings.fields.item')}</dt>
        <dd>{`${routing.itemCode} – ${routing.itemName}`}</dd>
        <dt>{t('manufacturing:boms.fields.revision')}</dt>
        <dd>{routing.revision}</dd>
      </dl>
      <RoutingOperations routing={routing} editable={canWrite && isDraft} busy={busy || reloading} saves={steps} />
      <RoutingRevisions routing={routing} />
    </div>
  );
}
