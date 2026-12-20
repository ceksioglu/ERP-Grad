import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useFormat } from '@/shared/format';
import { Button, ConfirmButton, DataTable, SaveBar, Section, type Column } from '@/shared/ui';
import { useManufacturableItems } from '../plans/queries';
import { BomLineForm } from './BomLineForm';
import { bomKeys } from './queries';
import { lineRequest, lineValues, perUnit, useBomNumbers, type Bom, type BomLine, type BomLineRequest } from './values';

type Editing = { kind: 'new' } | { kind: 'change'; line: BomLine };

/**
 * What goes into the item. A draft's components are added, changed and removed here. A line save without a clear
 * answer reopens its dialog after a reload, locked, with Retry.
 */
export function BomLines({ bom, editable, busy }: { bom: Bom; editable: boolean; busy: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const numbers = useBomNumbers();
  const items = useManufacturableItems();
  const id = bom.bomId;
  const [editing, setEditing] = useState<Editing | null>(null);
  const lineSave = useSave({
    id: `manufacturing.bom.${id}.line`,
    refresh: [bomKeys.all],
    onSaved: () => setEditing(null),
  });
  const removeSave = useSave({ id: `manufacturing.bom.${id}.line-remove`, refresh: [bomKeys.all] });
  const locked = busy || lineSave.locked || removeSave.locked;
  const unit = items.data?.items.find((item) => item.itemId === bom.itemId)?.unitLabel;

  // A pending save from before a reload reopens its dialog, with its own request: Retry sends that one again.
  const pending = lineSave.pending;
  const pendingLine = bom.lines.find((line) => line.bomLineId === Number(pending?.params?.path?.lineId));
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

  // Once the BOM is no longer a draft, its old line messages are gone; one still waiting for an answer stays.
  const shows = (save: typeof lineSave) =>
    save.status !== 'idle' && (editable || save.status === 'pending' || save.status === 'refreshFailed');

  const columns: Column<BomLine>[] = [
    { key: 'no', header: t('manufacturing:boms.lines.no'), align: 'end', cell: (row) => row.lineNo },
    {
      key: 'component',
      header: t('manufacturing:boms.lines.component'),
      cell: (row) => `${row.componentCode} – ${row.componentName}`,
    },
    {
      key: 'quantity',
      header: t('manufacturing:boms.lines.quantity'),
      align: 'end',
      cell: (row) => numbers.quantity(row.quantityPer, row.unitLabel),
    },
    {
      key: 'scrap',
      header: t('manufacturing:boms.lines.scrap'),
      align: 'end',
      cell: (row) => numbers.percent(row.scrapPercent),
    },
    {
      key: 'perUnit',
      header: t('manufacturing:boms.lines.perUnit'),
      align: 'end',
      cell: (row) => numbers.quantity(perUnit(row, bom.baseQuantity), row.unitLabel),
    },
    ...(editable
      ? [
          {
            key: 'actions',
            header: <span className="visually-hidden">{t('manufacturing:boms.lines.actions')}</span>,
            align: 'end' as const,
            // Inline, not in a ui-row: the cell doesn't wrap, so both buttons stay on the line's one row.
            cell: (row: BomLine) => (
              <>
                <Button variant="ghost" disabled={locked} onClick={() => start({ kind: 'change', line: row })}>
                  {t('manufacturing:boms.lines.change')}
                </Button>{' '}
                <ConfirmButton
                  variant="ghost"
                  disabled={locked}
                  title={t('manufacturing:boms.lines.removeTitle', { no: row.lineNo })}
                  message={t('manufacturing:boms.lines.removeMessage', {
                    component: `${row.componentCode} – ${row.componentName}`,
                  })}
                  onConfirm={() => {
                    clearFinished();
                    void removeSave.save(
                      saveRequest('delete', '/api/boms/{id}/lines/{lineId}', {
                        params: { path: { id, lineId: row.bomLineId } },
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

  const pendingBody = pending?.body as BomLineRequest | undefined;
  return (
    <Section
      title={t('manufacturing:boms.lines.title')}
      description={t('manufacturing:boms.lines.note', { base: format.quantity(bom.baseQuantity, unit) })}
      actions={
        editable && (
          <Button variant="primary" disabled={locked} onClick={() => start({ kind: 'new' })}>
            {t('manufacturing:boms.lines.add')}
          </Button>
        )
      }
    >
      {bom.lines.length === 0 ? (
        <p className="ui-state">
          {editable ? t('manufacturing:boms.lines.emptyDraft') : t('manufacturing:boms.lines.empty')}
        </p>
      ) : (
        <DataTable
          caption={t('manufacturing:boms.lines.title')}
          columns={columns}
          rows={bom.lines}
          rowKey={(row) => row.bomLineId}
        />
      )}
      {shows(removeSave) && <SaveBar save={removeSave} />}
      {!open && shows(lineSave) && <SaveBar save={lineSave} />}
      {open && (
        <BomLineForm
          key={open.kind === 'change' ? open.line.bomLineId : 'new'}
          title={
            open.kind === 'change'
              ? t('manufacturing:boms.lines.changeTitle', { no: open.line.lineNo })
              : t('manufacturing:boms.lines.addTitle')
          }
          initial={lineValues(
            pendingBody ?? (open.kind === 'change' ? lineRequest(open.line) : undefined),
            numbers.input,
          )}
          bom={bom}
          current={open.kind === 'change' ? open.line : undefined}
          save={lineSave}
          submitLabel={open.kind === 'change' ? t('shared:actions.save') : t('manufacturing:boms.lines.add')}
          onClose={() => {
            if (lineSave.status === 'refused') lineSave.reset(); // a refusal belongs to the dialog that was closed
            setEditing(null);
          }}
          onSubmit={(body) =>
            void lineSave.save(
              open.kind === 'change'
                ? saveRequest('put', '/api/boms/{id}/lines/{lineId}', {
                    params: { path: { id, lineId: open.line.bomLineId } },
                    body,
                  })
                : saveRequest('post', '/api/boms/{id}/lines', { params: { path: { id } }, body }),
            )
          }
        />
      )}
    </Section>
  );
}
