import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { saveRequest } from '@/shared/api/saves';
import { useCan, useSession } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { Button, DataTable, QueryView, SaveBar, Section, StatusBadge, type Column } from '@/shared/ui';
import { ItemQuantity } from '../orders/names';
import { useItems } from '../orders/queries';
import type { Order, OrderLine } from '../orders/values';
import { CompleteShipment } from './CompleteShipment';
import { HandOverShipment } from './HandOverShipment';
import { PrepareShipment } from './PrepareShipment';
import { ReverseShipment } from './ReverseShipment';
import { useEmployees, useLocations, useShipments } from './queries';
import { useShipmentSaves } from './saves';
import {
  canComplete,
  canHandOver,
  canReverse,
  employeeName,
  isOpen,
  shippableLines,
  shipsFrom,
  shipmentLabelPath,
  type ShipmentDocument,
} from './values';

/**
 * A confirmed order's shipments. Each is prepared first, with someone responsible for it; stock moves only when that
 * person completes it with what actually left. Its preparer or an Admin can make someone else responsible until then.
 * What has shipped can be taken back until its line is invoiced. A cancelled order only shows what it has.
 */
export function OrderShipments({ order, reloading }: { order: Order; reloading: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Sales');
  const documents = useShipments(order.orderId);
  const saves = useShipmentSaves(order.orderId);
  // What can ship is worked out from the order and its shipments, so nothing starts while they are being read again.
  const blocked = saves.locked || reloading || documents.fetchStatus !== 'idle';
  const from = shipsFrom(order);

  return (
    <Section
      title={t('sales:shipments.title')}
      description={
        order.status === 'CONFIRMED' && (
          <>
            {t('sales:shipments.description')}
            {from && ` ${t('sales:shipments.notBefore', { date: format.date(from) })}`}
          </>
        )
      }
      actions={
        canWrite &&
        shippableLines(order).length > 0 && (
          <Button
            variant="primary"
            disabled={blocked || !documents.isSuccess}
            onClick={() => saves.open({ kind: 'prepare' })}
          >
            {t('sales:shipments.prepare')}
          </Button>
        )
      }
    >
      <QueryView query={documents}>
        {(rows) => <Shipments order={order} documents={rows} saves={saves} blocked={blocked} />}
      </QueryView>
    </Section>
  );
}

function Shipments({
  order,
  documents,
  saves,
  blocked,
}: {
  order: Order;
  documents: ShipmentDocument[];
  saves: ReturnType<typeof useShipmentSaves>;
  blocked: boolean;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Sales');
  const isAdmin = useCan('Admin');
  const employeeId = useSession().user!.employeeId;
  const employees = useEmployees().data;
  const locations = useLocations().data;
  const items = useItems().data?.items;

  const lineOf = (row: ShipmentDocument) => order.lines.find((line) => line.orderLineId === row.orderLineId)!;
  const codeOf = (locationId: number) =>
    locations?.find((location) => location.locationId === locationId)?.locationCode ?? `#${locationId}`;
  const lineLabel = (line: OrderLine) =>
    t('sales:shipments.lineOption', {
      no: line.lineNo,
      item: items?.find((item) => item.itemId === line.itemId)?.itemCode ?? `#${line.itemId}`,
    });
  const nameOf = (id: number) => {
    const employee = employees?.find((one) => one.employeeId === id);
    return employee ? employeeName(employee) : `#${id}`;
  };

  const actor = { employeeId, isAdmin };
  const allowed = {
    complete: (row: ShipmentDocument) => canWrite && canComplete(order, row, actor),
    handOver: (row: ShipmentDocument) => canWrite && canHandOver(order, row, actor),
    reverse: (row: ShipmentDocument) => canWrite && canReverse(order, row),
  };

  const { dialog, dismiss } = saves;
  // What an open dialog does can stop being possible: the shipment is done or someone else's, the order is cancelled.
  // It closes then, as its button goes. While its save waits for an answer it stays, for Retry.
  const about =
    dialog && dialog.kind !== 'prepare'
      ? documents.find(
          (row) =>
            (dialog.kind === 'reverse' ? row.shipmentId === dialog.shipmentId : row.documentId === dialog.documentId) &&
            (saves.locked || allowed[dialog.kind](row)),
        )
      : undefined;
  const send = { path: { orderId: order.orderId, documentId: about?.documentId ?? 0 } };
  const preparing = dialog?.kind === 'prepare' && (saves.locked || shippableLines(order).length > 0);
  const shown = preparing || about ? dialog : null;
  const over = dialog !== null && shown === null;
  useEffect(() => {
    if (over) dismiss(); // or it would open again by itself when the shipment is handed back
  }, [over, dismiss]);

  const columns: Column<ShipmentDocument>[] = [
    {
      key: 'number',
      header: t('sales:shipments.number'),
      nowrap: true,
      cell: (row) =>
        canWrite && !blocked && order.status === 'CONFIRMED' && isOpen(row) && row.orderId === order.orderId ? (
          <Link
            to={shipmentLabelPath(order.orderId, row.documentId)}
            aria-label={`${row.shipmentNumber}: ${t('sales:shipmentLabel.open')}`}
            title={t('sales:shipmentLabel.open')}
          >
            {row.shipmentNumber}
          </Link>
        ) : (
          row.shipmentNumber
        ),
    },
    // The lines above have the full names.
    { key: 'line', header: t('sales:shipments.line'), nowrap: true, cell: (row) => lineLabel(lineOf(row)) },
    { key: 'from', header: t('sales:shipments.from'), nowrap: true, cell: (row) => codeOf(row.locationId) },
    {
      key: 'prepared',
      header: t('sales:shipments.preparedQuantity'),
      align: 'end',
      cell: (row) => <ItemQuantity itemId={lineOf(row).itemId} value={row.preparedQuantity} />,
    },
    {
      key: 'shipped',
      header: t('sales:shipments.shippedQuantity'),
      align: 'end',
      cell: (row) =>
        isOpen(row) ? '–' : <ItemQuantity itemId={lineOf(row).itemId} value={row.actualQuantity ?? undefined} />,
    },
    { key: 'responsible', header: t('sales:shipments.responsible'), cell: (row) => nameOf(row.responsibleEmployeeId) },
    {
      key: 'status',
      header: t('sales:shipments.status'),
      // Not nowrap: the date goes under "reversed", or the row gets too wide for its button.
      cell: (row) =>
        isOpen(row) ? (
          <StatusBadge label={t('sales:shipments.prepared')} tone="info" />
        ) : row.isReversed ? (
          // What left came back, so it no longer counts as shipped. When it left stays readable next to that.
          <>
            <StatusBadge label={t('sales:shipments.reversed')} tone="neutral" />{' '}
            {t('sales:shipments.shippedOn', { date: format.date(row.completedOn) })}
          </>
        ) : (
          <StatusBadge label={t('sales:shipments.shippedOn', { date: format.date(row.completedOn) })} tone="success" />
        ),
    },
    ...(documents.some((row) => allowed.complete(row) || allowed.handOver(row) || allowed.reverse(row))
      ? [
          {
            key: 'actions',
            header: <span className="visually-hidden">{t('sales:shipments.actions')}</span>,
            align: 'end' as const,
            // Inline, not in a ui-row: the cell doesn't wrap, so both buttons stay on the shipment's one row.
            cell: (row: ShipmentDocument) => (
              <>
                {allowed.handOver(row) && (
                  <Button
                    variant="ghost"
                    disabled={blocked}
                    onClick={() => saves.open({ kind: 'handOver', documentId: row.documentId })}
                  >
                    {t('sales:shipments.handOver')}
                  </Button>
                )}{' '}
                {allowed.complete(row) && (
                  <Button
                    disabled={blocked}
                    onClick={() => saves.open({ kind: 'complete', documentId: row.documentId })}
                  >
                    {t('sales:shipments.complete')}
                  </Button>
                )}
                {allowed.reverse(row) && (
                  <Button
                    variant="ghost"
                    disabled={blocked}
                    onClick={() => saves.open({ kind: 'reverse', shipmentId: row.shipmentId! })}
                  >
                    {t('sales:shipments.reverse')}
                  </Button>
                )}
              </>
            ),
          },
        ]
      : []),
  ];

  return (
    <>
      {documents.length === 0 ? (
        <p className="ui-state">{t('sales:shipments.empty')}</p>
      ) : (
        <DataTable
          caption={t('sales:shipments.title')}
          columns={columns}
          rows={documents}
          rowKey={(row) => row.documentId}
        />
      )}
      {[saves.prepare, saves.complete, saves.handOver, saves.reverse].map(
        (save, index) =>
          save.status !== 'idle' && !(shown && save === saves[shown.kind]) && <SaveBar key={index} save={save} />,
      )}
      {shown?.kind === 'prepare' && (
        <PrepareShipment
          order={order}
          documents={documents}
          employeeId={employeeId}
          save={saves.prepare}
          blocked={blocked}
          onClose={saves.close}
          onSubmit={(body) =>
            void saves.prepare.save(
              saveRequest('post', '/api/sales-orders/{orderId}/shipment-documents', {
                params: { path: { orderId: order.orderId } },
                body,
              }),
            )
          }
        />
      )}
      {shown?.kind === 'complete' && about && (
        <CompleteShipment
          document={about}
          line={lineOf(about)}
          from={codeOf(about.locationId)}
          save={saves.complete}
          blocked={blocked}
          onClose={saves.close}
          onSubmit={(body) =>
            void saves.complete.save(
              saveRequest('post', '/api/sales-orders/{orderId}/shipment-documents/{documentId}/completion', {
                params: send,
                body,
              }),
            )
          }
        />
      )}
      {shown?.kind === 'reverse' && about && (
        <ReverseShipment
          document={about}
          from={codeOf(about.locationId)}
          save={saves.reverse}
          blocked={blocked}
          onClose={saves.close}
          onSubmit={(body) =>
            void saves.reverse.save(
              saveRequest('post', '/api/sales-orders/{orderId}/shipments/{shipmentId}/reversal', {
                params: { path: { orderId: order.orderId, shipmentId: about.shipmentId! } },
                body,
              }),
            )
          }
        />
      )}
      {shown?.kind === 'handOver' && about && (
        <HandOverShipment
          document={about}
          save={saves.handOver}
          blocked={blocked}
          onClose={saves.close}
          onSubmit={(body) =>
            void saves.handOver.save(
              saveRequest('post', '/api/sales-orders/{orderId}/shipment-documents/{documentId}/responsibility', {
                params: send,
                body,
              }),
            )
          }
        />
      )}
    </>
  );
}
