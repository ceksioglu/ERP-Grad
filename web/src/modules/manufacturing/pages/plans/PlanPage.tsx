import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { Button, ConfirmButton, LinkButton, Message, PageHeader, QueryView, SaveBar, StatusBadge } from '@/shared/ui';
import { useLineSaves } from '../../line-saves';
import { PlanForm } from './PlanForm';
import { PlanLines, type EditingPlanLine } from './PlanLines';
import { PlanRequirementsSection } from './PlanRequirements';
import { planKeys, useEmployee, usePlan, usePlanRequisitions } from './queries';
import { planValues, statusTone, type Plan, type PlanRequest } from './values';

/**
 * One plan, top to bottom: its name and period, its lines, and its requirements. Production changes drafts and
 * approves them; an approved plan can be closed once its production orders are finished.
 */
export function PlanPage() {
  const id = Number(useParams().id);
  const plan = usePlan(id);
  return (
    <QueryView query={plan}>
      {(details) => <PlanDetails plan={details} reloading={plan.fetchStatus !== 'idle'} />}
    </QueryView>
  );
}

/** `reloading`: the plan is being read again, or waits for a connection to do so. Nothing is sent until it's current. */
function PlanDetails({ plan, reloading }: { plan: Plan; reloading: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const canWrite = useCan('Write.Manufacturing');
  const id = plan.planId;
  const isDraft = plan.status === 'DRAFT';
  const refresh = [planKeys.all];
  const edit = useSave({ id: `manufacturing.plan.${id}.edit`, refresh });
  const status = useSave({ id: `manufacturing.plan.${id}.status`, refresh });
  const remove = useSave({
    id: `manufacturing.plan.${id}.delete`,
    refresh: [planKeys.lists()],
    onSaved: () => void navigate('..', { replace: true }),
  });
  const lines = useLineSaves<EditingPlanLine>(
    { save: `manufacturing.plan.${id}.line`, remove: `manufacturing.plan.${id}.line-remove` },
    refresh,
  );
  const busy = edit.locked || status.locked || remove.locked;
  // Approving makes the lines final, so it waits until every change is settled and what's shown is current.
  const unsettled = busy || lines.locked || reloading;
  const requisitionsRead = usePlanRequisitions(plan);
  const requisitions = requisitionsRead.data?.items ?? [];
  // Closing withdrew the requisition unless Purchasing had approved it: then only Purchasing can leave it unordered, or
  // cancel an order it already placed. A requisition is CLOSED once everything on it is ordered. That's also how a plan
  // that went well ends, so it's information, not a warning.
  const numbersOf = (state: string) =>
    plan.status === 'CLOSED'
      ? requisitions
          .filter((one) => one.status === state)
          .map((one) => one.requisitionNo)
          .join(', ')
      : '';
  const stillBought = numbersOf('APPROVED');
  const ordered = numbersOf('CLOSED');
  const pendingEdit = edit.pending?.body as PlanRequest | undefined;

  const actions = (
    <>
      {!isDraft && <LinkButton to={`/manufacturing/orders?planId=${id}`}>{t('manufacturing:plans.orders')}</LinkButton>}
      {canWrite && isDraft && (
        <ConfirmButton
          variant="danger"
          disabled={unsettled}
          busy={remove.status === 'saving'}
          title={t('manufacturing:plans.deleteTitle', { number: plan.planNo })}
          message={t('manufacturing:plans.deleteMessage')}
          onConfirm={() =>
            void remove.save(saveRequest('delete', '/api/production-plans/{id}', { params: { path: { id } } }))
          }
        >
          {t('manufacturing:plans.delete')}
        </ConfirmButton>
      )}
      {canWrite && isDraft && (
        <ConfirmButton
          variant="primary"
          confirmVariant="primary"
          disabled={unsettled}
          busy={status.status === 'saving'}
          title={t('manufacturing:plans.approveTitle', { number: plan.planNo })}
          message={t('manufacturing:plans.approveMessage')}
          onConfirm={() =>
            void status.save(saveRequest('post', '/api/production-plans/{id}/approve', { params: { path: { id } } }))
          }
        >
          {t('manufacturing:plans.approve')}
        </ConfirmButton>
      )}
      {canWrite && plan.status === 'APPROVED' && (
        <ConfirmButton
          confirmVariant="primary"
          disabled={unsettled}
          busy={status.status === 'saving'}
          title={t('manufacturing:plans.closeTitle', { number: plan.planNo })}
          message={t('manufacturing:plans.closeMessage')}
          onConfirm={() =>
            void status.save(saveRequest('post', '/api/production-plans/{id}/close', { params: { path: { id } } }))
          }
        >
          {t('manufacturing:plans.close')}
        </ConfirmButton>
      )}
    </>
  );

  const editable = canWrite && isDraft;
  return (
    <div className="ui-stack">
      <PageHeader
        title={`${plan.planNo} · ${plan.planName}`}
        description={<StatusBadge label={plan.statusLabel} tone={statusTone(plan.status)} />}
        back=".."
        actions={actions}
      />
      {status.status !== 'idle' && <SaveBar save={status} />}
      {remove.status !== 'idle' && <SaveBar save={remove} />}
      {requisitionsRead.isError && (
        <Message
          tone="warning"
          action={
            <Button onClick={() => void requisitionsRead.refetch()} busy={requisitionsRead.isFetching}>
              {t('shared:actions.retry')}
            </Button>
          }
        >
          {t('manufacturing:plans.requisitionUnknown')}
        </Message>
      )}
      {stillBought && (
        <Message tone="warning">{t('manufacturing:plans.stillBought', { numbers: stillBought })}</Message>
      )}
      {ordered && <Message tone="info">{t('manufacturing:plans.alreadyOrdered', { numbers: ordered })}</Message>}
      <dl className="ui-card ui-details">
        {!editable && (
          <>
            <dt>{t('manufacturing:plans.fields.period')}</dt>
            <dd>{`${format.date(plan.periodStart)} – ${format.date(plan.periodEnd)}`}</dd>
          </>
        )}
        <dt>{t('manufacturing:plans.fields.createdBy')}</dt>
        <dd>
          <EmployeeName id={plan.createdBy} />
        </dd>
        {plan.approvedBy != null && (
          <>
            <dt>{t('manufacturing:plans.fields.approvedBy')}</dt>
            <dd>
              <EmployeeName id={plan.approvedBy} />
            </dd>
          </>
        )}
        {requisitions.length > 0 && (
          <>
            <dt>{t('manufacturing:plans.fields.requisition')}</dt>
            {requisitions.map((one) => (
              <dd key={one.requisitionId}>
                <Link to={`/purchasing/requisitions/${one.requisitionId}`}>{one.requisitionNo}</Link> ({one.statusLabel}
                )
              </dd>
            ))}
          </>
        )}
      </dl>
      {editable && (
        <PlanForm
          initial={planValues(pendingEdit ?? plan)}
          save={edit}
          blocked={busy}
          reloading={reloading}
          submitLabel={t('shared:actions.save')}
          onSubmit={(body) =>
            void edit.save(saveRequest('put', '/api/production-plans/{id}', { params: { path: { id } }, body }))
          }
        />
      )}
      <PlanLines
        plan={plan}
        editable={editable}
        canOrder={canWrite && plan.status === 'APPROVED'}
        busy={busy || reloading}
        saves={lines}
      />
      <PlanRequirementsSection plan={plan} />
    </div>
  );
}

/** "Ayşe Yılmaz (E-0002)", or the number alone until the name comes. */
function EmployeeName({ id }: { id: number }) {
  const employee = useEmployee(id);
  if (!employee.data) return <>#{id}</>;
  return <>{`${employee.data.firstName} ${employee.data.lastName} (${employee.data.employeeNo})`}</>;
}
