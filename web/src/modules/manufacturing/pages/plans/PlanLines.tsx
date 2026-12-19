import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useFormat } from '@/shared/format';
import { Button, ConfirmButton, DataTable, LinkButton, SaveBar, Section, type Column } from '@/shared/ui';
import { PlanLineForm } from './PlanLineForm';
import { planKeys } from './queries';
import { lineRequest, lineValues, type Plan, type PlanLine, type PlanLineRequest } from './values';

type Editing = { kind: 'new' } | { kind: 'change'; line: PlanLine };

/**
 * What the plan makes. A draft's lines are added, changed and removed here; each change reloads the plan and its
 * requirements. A line save without a clear answer reopens its dialog after a reload, locked, with Retry.
 */
export function PlanLines({
  plan,
  editable,
  canOrder,
  busy,
}: {
  plan: Plan;
  editable: boolean;
  /** An approved plan, and someone who can write: each line with quantity left offers a new production order. */
  canOrder: boolean;
  busy: boolean;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const id = plan.planId;
  const [editing, setEditing] = useState<Editing | null>(null);
  const lineSave = useSave({
    id: `manufacturing.plan.${id}.line`,
    refresh: [planKeys.all],
    onSaved: () => setEditing(null),
  });
  const removeSave = useSave({ id: `manufacturing.plan.${id}.line-remove`, refresh: [planKeys.all] });
  const locked = busy || lineSave.locked || removeSave.locked;

  // A pending save from before a reload reopens its dialog, with its own request: Retry sends that one again.
  const pending = lineSave.pending;
  const pendingLine = plan.lines.find((line) => line.planLineId === Number(pending?.params?.path?.lineId));
  const open: Editing | null =
    editing ?? (pending ? (pendingLine ? { kind: 'change', line: pendingLine } : { kind: 'new' }) : null);

  // Only the latest line action's message stays: one that has finished goes when the next one starts.
  function clearFinished() {
    for (const save of [lineSave, removeSave]) if (save.status === 'saved' || save.status === 'refused') save.reset();
  }

  function start(next: Editing) {
    clearFinished();
    setEditing(next);
  }

  // Once the plan is no longer a draft, its old line messages are gone; one still waiting for an answer stays.
  const shows = (save: typeof lineSave) =>
    save.status !== 'idle' && (editable || save.status === 'pending' || save.status === 'refreshFailed');

  const columns: Column<PlanLine>[] = [
    { key: 'no', header: t('manufacturing:plans.lines.no'), align: 'end', cell: (row) => row.lineNo },
    {
      key: 'item',
      header: t('manufacturing:plans.lines.item'),
      cell: (row) => `${row.itemCode} – ${row.itemName}`,
    },
    {
      key: 'for',
      nowrap: true,
      header: t('manufacturing:plans.lines.for'),
      cell: (row) => row.salesOrderNo ?? t('manufacturing:plans.lines.forStock'),
    },
    {
      key: 'quantity',
      header: t('manufacturing:plans.lines.quantity'),
      align: 'end',
      cell: (row) => format.quantity(row.plannedQuantity, row.unitLabel),
    },
    ...(plan.status === 'DRAFT'
      ? []
      : [
          {
            key: 'assigned',
            header: t('manufacturing:plans.lines.assigned'),
            align: 'end' as const,
            cell: (row: PlanLine) => format.quantity(row.assignedQuantity, row.unitLabel),
          },
        ]),
    {
      key: 'start',
      nowrap: true,
      header: t('manufacturing:plans.lines.start'),
      cell: (row) => format.date(row.plannedStartDate),
    },
    {
      key: 'finish',
      nowrap: true,
      header: t('manufacturing:plans.lines.finish'),
      cell: (row) => format.date(row.plannedFinishDate),
    },
    ...(canOrder
      ? [
          {
            key: 'order',
            header: <span className="visually-hidden">{t('manufacturing:plans.lines.actions')}</span>,
            align: 'end' as const,
            cell: (row: PlanLine) =>
              row.assignedQuantity < row.plannedQuantity && (
                <LinkButton
                  variant="ghost"
                  to={`/manufacturing/orders/new?planId=${plan.planId}&lineId=${row.planLineId}`}
                >
                  {t('manufacturing:plans.lines.newOrder')}
                </LinkButton>
              ),
          },
        ]
      : []),
    ...(editable
      ? [
          {
            key: 'actions',
            header: <span className="visually-hidden">{t('manufacturing:plans.lines.actions')}</span>,
            align: 'end' as const,
            // Inline, not in a ui-row: the cell doesn't wrap, so both buttons stay on the line's one row.
            cell: (row: PlanLine) => (
              <>
                <Button variant="ghost" disabled={locked} onClick={() => start({ kind: 'change', line: row })}>
                  {t('manufacturing:plans.lines.change')}
                </Button>{' '}
                <ConfirmButton
                  variant="ghost"
                  disabled={locked}
                  title={t('manufacturing:plans.lines.removeTitle', { no: row.lineNo })}
                  message={t('manufacturing:plans.lines.removeMessage')}
                  onConfirm={() => {
                    clearFinished();
                    void removeSave.save(
                      saveRequest('delete', '/api/production-plans/{id}/lines/{lineId}', {
                        params: { path: { id, lineId: row.planLineId } },
                      }),
                    );
                  }}
                >
                  {t('manufacturing:plans.lines.remove')}
                </ConfirmButton>
              </>
            ),
          },
        ]
      : []),
  ];

  const pendingBody = pending?.body as PlanLineRequest | undefined;
  return (
    <Section
      title={t('manufacturing:plans.lines.title')}
      description={plan.status === 'DRAFT' ? t('manufacturing:plans.lines.draftNote') : undefined}
      actions={
        editable && (
          <Button variant="primary" disabled={locked} onClick={() => start({ kind: 'new' })}>
            {t('manufacturing:plans.lines.add')}
          </Button>
        )
      }
    >
      {plan.lines.length === 0 ? (
        <p className="ui-state">{t('manufacturing:plans.lines.empty')}</p>
      ) : (
        <DataTable
          caption={t('manufacturing:plans.lines.title')}
          columns={columns}
          rows={plan.lines}
          rowKey={(row) => row.planLineId}
        />
      )}
      {shows(removeSave) && <SaveBar save={removeSave} />}
      {!open && shows(lineSave) && <SaveBar save={lineSave} />}
      {open && (
        <PlanLineForm
          key={open.kind === 'change' ? open.line.planLineId : 'new'}
          title={
            open.kind === 'change'
              ? t('manufacturing:plans.lines.changeTitle', { no: open.line.lineNo })
              : t('manufacturing:plans.lines.addTitle')
          }
          initial={lineValues(
            pendingBody ?? (open.kind === 'change' ? lineRequest(open.line) : undefined),
            plan,
            format,
          )}
          current={open.kind === 'change' ? open.line : undefined}
          save={lineSave}
          submitLabel={open.kind === 'change' ? t('shared:actions.save') : t('manufacturing:plans.lines.add')}
          onClose={() => {
            if (lineSave.status === 'refused') lineSave.reset(); // a refusal belongs to the dialog that was closed
            setEditing(null);
          }}
          onSubmit={(body) =>
            void lineSave.save(
              open.kind === 'change'
                ? saveRequest('put', '/api/production-plans/{id}/lines/{lineId}', {
                    params: { path: { id, lineId: open.line.planLineId } },
                    body,
                  })
                : saveRequest('post', '/api/production-plans/{id}/lines', { params: { path: { id } }, body }),
            )
          }
        />
      )}
    </Section>
  );
}
