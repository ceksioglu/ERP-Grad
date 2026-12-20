import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useFormat } from '@/shared/format';
import { Button, ConfirmButton, DataTable, SaveBar, Section, type Column } from '@/shared/ui';
import { OperationForm } from './OperationForm';
import { routingKeys } from './queries';
import {
  operationRequest,
  operationValues,
  routingTotals,
  type Operation,
  type OperationRequest,
  type Routing,
} from './values';

type Editing = { kind: 'new' } | { kind: 'change'; operation: Operation };

/**
 * The steps that make the item, in order, with their minutes added up below. A draft's steps are added, changed and
 * removed here. A step save without a clear answer reopens its dialog after a reload, locked, with Retry.
 */
export function RoutingOperations({ routing, editable, busy }: { routing: Routing; editable: boolean; busy: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const id = routing.routingId;
  const [editing, setEditing] = useState<Editing | null>(null);
  const operationSave = useSave({
    id: `manufacturing.routing.${id}.operation`,
    refresh: [routingKeys.all],
    onSaved: () => setEditing(null),
  });
  const removeSave = useSave({ id: `manufacturing.routing.${id}.operation-remove`, refresh: [routingKeys.all] });
  const locked = busy || operationSave.locked || removeSave.locked;

  // A pending save from before a reload reopens its dialog, with its own request: Retry sends that one again.
  const pending = operationSave.pending;
  const pendingOperation = routing.operations.find(
    (operation) => operation.routingOperationId === Number(pending?.params?.path?.operationId),
  );
  const open: Editing | null =
    editing ??
    (pending ? (pendingOperation ? { kind: 'change', operation: pendingOperation } : { kind: 'new' }) : null);

  // Only the latest step action's message stays: one that has finished goes when the next one starts.
  function clearFinished() {
    for (const save of [operationSave, removeSave]) {
      if (save.status === 'saved' || save.status === 'refused') save.reset();
    }
  }

  function start(next: Editing) {
    clearFinished();
    setEditing(next);
  }

  // Once the routing is no longer a draft, its old step messages are gone; one still waiting for an answer stays.
  const shows = (save: typeof operationSave) =>
    save.status !== 'idle' && (editable || save.status === 'pending' || save.status === 'refreshFailed');

  const minutes = (value: number) =>
    t('manufacturing:routings.operations.minutes', { minutes: format.quantity(value) });
  const columns: Column<Operation>[] = [
    { key: 'no', header: t('manufacturing:routings.operations.no'), align: 'end', cell: (row) => row.operationNo },
    { key: 'name', header: t('manufacturing:routings.operations.name'), cell: (row) => row.operationName },
    {
      key: 'workCenter',
      header: t('manufacturing:routings.operations.workCenter'),
      cell: (row) => `${row.workCenterCode} – ${row.workCenterName}`,
    },
    {
      key: 'setup',
      header: t('manufacturing:routings.operations.setup'),
      align: 'end',
      cell: (row) => minutes(row.setupMinutes),
    },
    {
      key: 'run',
      header: t('manufacturing:routings.operations.run'),
      align: 'end',
      cell: (row) => minutes(row.runMinutesPerUnit),
    },
    ...(editable
      ? [
          {
            key: 'actions',
            header: <span className="visually-hidden">{t('manufacturing:routings.operations.actions')}</span>,
            align: 'end' as const,
            // Inline, not in a ui-row: the cell doesn't wrap, so both buttons stay on the step's one row.
            cell: (row: Operation) => (
              <>
                <Button variant="ghost" disabled={locked} onClick={() => start({ kind: 'change', operation: row })}>
                  {t('manufacturing:boms.lines.change')}
                </Button>{' '}
                <ConfirmButton
                  variant="ghost"
                  disabled={locked}
                  title={t('manufacturing:routings.operations.removeTitle', { no: row.operationNo })}
                  message={t('manufacturing:routings.operations.removeMessage', { name: row.operationName })}
                  onConfirm={() => {
                    clearFinished();
                    void removeSave.save(
                      saveRequest('delete', '/api/routings/{id}/operations/{operationId}', {
                        params: { path: { id, operationId: row.routingOperationId } },
                      }),
                    );
                  }}
                >
                  {t('manufacturing:boms.lines.remove')}
                </ConfirmButton>
              </>
            ),
          },
        ]
      : []),
  ];

  const totals = routingTotals(routing.operations);
  const pendingBody = pending?.body as OperationRequest | undefined;
  return (
    <Section
      title={t('manufacturing:routings.operations.title')}
      description={t('manufacturing:routings.operations.note')}
      actions={
        editable && (
          <Button variant="primary" disabled={locked} onClick={() => start({ kind: 'new' })}>
            {t('manufacturing:routings.operations.add')}
          </Button>
        )
      }
    >
      {routing.operations.length === 0 ? (
        <p className="ui-state">
          {editable ? t('manufacturing:routings.operations.emptyDraft') : t('manufacturing:routings.operations.empty')}
        </p>
      ) : (
        <>
          <DataTable
            caption={t('manufacturing:routings.operations.title')}
            columns={columns}
            rows={routing.operations}
            rowKey={(row) => row.routingOperationId}
          />
          <p>
            {t('manufacturing:routings.operations.totals', {
              setup: format.quantity(totals.setup),
              run: format.quantity(totals.run),
            })}
          </p>
        </>
      )}
      {shows(removeSave) && <SaveBar save={removeSave} />}
      {!open && shows(operationSave) && <SaveBar save={operationSave} />}
      {open && (
        <OperationForm
          key={open.kind === 'change' ? open.operation.routingOperationId : 'new'}
          title={
            open.kind === 'change'
              ? t('manufacturing:routings.operations.changeTitle', { no: open.operation.operationNo })
              : t('manufacturing:routings.operations.addTitle')
          }
          initial={operationValues(
            pendingBody ?? (open.kind === 'change' ? operationRequest(open.operation) : undefined),
            format.numberInput,
          )}
          current={open.kind === 'change' ? open.operation : undefined}
          save={operationSave}
          submitLabel={open.kind === 'change' ? t('shared:actions.save') : t('manufacturing:routings.operations.add')}
          onClose={() => {
            if (operationSave.status === 'refused') operationSave.reset(); // a refusal belongs to the closed dialog
            setEditing(null);
          }}
          onSubmit={(body) =>
            void operationSave.save(
              open.kind === 'change'
                ? saveRequest('put', '/api/routings/{id}/operations/{operationId}', {
                    params: { path: { id, operationId: open.operation.routingOperationId } },
                    body,
                  })
                : saveRequest('post', '/api/routings/{id}/operations', { params: { path: { id } }, body }),
            )
          }
        />
      )}
    </Section>
  );
}
