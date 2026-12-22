import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useFormat } from '@/shared/format';
import { Button, ConfirmButton, DataTable, SaveBar, Section, type Column } from '@/shared/ui';
import { ItemName, ItemQuantity } from './names';
import { OrderLineForm } from './OrderLineForm';
import { orderKeys } from './queries';
import { lineValues, type Order, type OrderLine, type OrderLineRequest } from './values';

type Editing = { kind: 'new' } | { kind: 'change'; line: OrderLine };

/**
 * What the customer ordered. A draft's lines are added, changed and removed here; a confirmed order's show how much
 * has shipped and can be invoiced. A line save without a clear answer reopens its dialog after a reload, with Retry.
 */
export function OrderLines({ order, editable, busy }: { order: Order; editable: boolean; busy: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const id = order.orderId;
  const [editing, setEditing] = useState<Editing | null>(null);
  const lineSave = useSave({
    id: `sales.order.${id}.line`,
    refresh: [orderKeys.one(id)],
    onSaved: () => setEditing(null),
  });
  const removeSave = useSave({ id: `sales.order.${id}.line-remove`, refresh: [orderKeys.one(id)] });
  const locked = busy || lineSave.locked || removeSave.locked;

  // A pending save from before a reload reopens its dialog, with its own request: Retry sends that one again.
  const pending = lineSave.pending;
  const pendingLine = order.lines.find((line) => line.orderLineId === Number(pending?.params?.path?.lineId));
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

  // Once the order is confirmed, its old line messages are gone; one still waiting for an answer stays.
  const shows = (save: typeof lineSave) =>
    save.status !== 'idle' && (editable || save.status === 'pending' || save.status === 'refreshFailed');

  const quantity = (key: string, header: string, value: (row: OrderLine) => number | undefined): Column<OrderLine> => ({
    key,
    header,
    align: 'end',
    cell: (row) => <ItemQuantity itemId={row.itemId} value={value(row)} />,
  });

  const columns: Column<OrderLine>[] = [
    { key: 'no', header: t('sales:orders.lines.no'), align: 'end', cell: (row) => row.lineNo },
    { key: 'item', header: t('sales:orders.lines.item'), cell: (row) => <ItemName id={row.itemId} /> },
    quantity('quantity', t('sales:orders.lines.quantity'), (row) => row.quantity),
    ...(order.status === 'CONFIRMED'
      ? [
          quantity('shipped', t('sales:orders.lines.shipped'), (row) => row.progress?.shippedQuantity),
          quantity('toShip', t('sales:orders.lines.toShip'), (row) => row.progress?.remainingToShipQuantity),
          quantity('toInvoice', t('sales:orders.lines.toInvoice'), (row) => row.progress?.availableToInvoiceQuantity),
        ]
      : []),
    {
      key: 'price',
      header: t('sales:orders.lines.unitPrice'),
      align: 'end',
      cell: (row) => format.money(row.unitPrice, order.currencyCode),
    },
    {
      key: 'tax',
      header: t('sales:orders.lines.taxRate'),
      align: 'end',
      cell: (row) => t('sales:orders.lines.taxValue', { rate: format.quantity(row.taxRate) }),
    },
    ...(editable
      ? [
          {
            key: 'actions',
            header: <span className="visually-hidden">{t('sales:orders.lines.actions')}</span>,
            align: 'end' as const,
            // Inline, not in a ui-row: the cell doesn't wrap, so both buttons stay on the line's one row.
            cell: (row: OrderLine) => (
              <>
                <Button variant="ghost" disabled={locked} onClick={() => start({ kind: 'change', line: row })}>
                  {t('sales:orders.lines.change')}
                </Button>{' '}
                <ConfirmButton
                  variant="ghost"
                  disabled={locked}
                  title={t('sales:orders.lines.removeTitle', { no: row.lineNo })}
                  message={t('sales:orders.lines.removeMessage')}
                  onConfirm={() => {
                    clearFinished();
                    void removeSave.save(
                      saveRequest('delete', '/api/sales-orders/{id}/lines/{lineId}', {
                        params: { path: { id, lineId: row.orderLineId } },
                      }),
                    );
                  }}
                >
                  {t('sales:orders.lines.remove')}
                </ConfirmButton>
              </>
            ),
          },
        ]
      : []),
  ];

  const pendingBody = pending?.body as OrderLineRequest | undefined;
  return (
    <Section
      title={t('sales:orders.lines.title')}
      description={editable ? t('sales:orders.lines.draftNote') : undefined}
      actions={
        editable && (
          <Button variant="primary" disabled={locked} onClick={() => start({ kind: 'new' })}>
            {t('sales:orders.lines.add')}
          </Button>
        )
      }
    >
      {order.lines.length === 0 ? (
        <p className="ui-state">{t('sales:orders.lines.empty')}</p>
      ) : (
        <DataTable
          caption={t('sales:orders.lines.title')}
          columns={columns}
          rows={order.lines}
          rowKey={(row) => row.orderLineId}
        />
      )}
      {shows(removeSave) && <SaveBar save={removeSave} />}
      {!open && shows(lineSave) && <SaveBar save={lineSave} />}
      {open && (
        <OrderLineForm
          key={open.kind === 'change' ? open.line.orderLineId : 'new'}
          title={
            open.kind === 'change'
              ? t('sales:orders.lines.changeTitle', { no: open.line.lineNo })
              : t('sales:orders.lines.addTitle')
          }
          initial={lineValues(pendingBody ?? (open.kind === 'change' ? open.line : undefined), format)}
          currencyCode={order.currencyCode}
          save={lineSave}
          submitLabel={open.kind === 'change' ? t('shared:actions.save') : t('sales:orders.lines.add')}
          onClose={() => {
            if (lineSave.status === 'refused') lineSave.reset(); // a refusal belongs to the dialog that was closed
            setEditing(null);
          }}
          onSubmit={(body) =>
            void lineSave.save(
              open.kind === 'change'
                ? saveRequest('put', '/api/sales-orders/{id}/lines/{lineId}', {
                    params: { path: { id, lineId: open.line.orderLineId } },
                    body,
                  })
                : saveRequest('post', '/api/sales-orders/{id}/lines', { params: { path: { id } }, body }),
            )
          }
        />
      )}
    </Section>
  );
}
