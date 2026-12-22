import { useTranslation } from 'react-i18next';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useFormat } from '@/shared/format';
import { ConfirmButton, DataTable, SaveBar, Section, StatusBadge, type Column } from '@/shared/ui';
import { EmployeeName } from './EmployeeName';
import { orderKeys } from './queries';
import {
  allows,
  operationActions,
  operationTone,
  showsSave,
  type Order,
  type OrderOperation,
  type OrderPart,
} from './values';

/**
 * The order's steps, from its routing (MFG-11), in order. While the order is in progress, each one starts once the
 * one before it has started, and completes once the one before it has completed. The employee who starts it is its
 * operator.
 */
export function OrderOperations({
  order,
  canWrite,
  busy,
  latest,
  onAction,
}: {
  order: Order;
  canWrite: boolean;
  /** Something else about the order isn't settled, or it is being read again: nothing starts or is sent. */
  busy: boolean;
  latest: OrderPart | null;
  onAction: (part: OrderPart) => void;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const id = order.productionOrderId;
  const save = useSave({ id: `manufacturing.order.${id}.operation`, refresh: [orderKeys.one(id)] });
  const locked = busy || save.locked;
  const writable = canWrite && allows(order).operations;
  const { canStart, canComplete } = operationActions(order.operations);
  const operations = [...order.operations].sort((a, b) => a.operationNo - b.operationNo);

  function act(operation: OrderOperation, action: 'start' | 'complete') {
    if (save.status === 'saved' || save.status === 'refused') save.reset();
    onAction('operations');
    void save.save(
      saveRequest('post', `/api/production-orders/{id}/operations/{operationId}/${action}`, {
        params: { path: { id, operationId: operation.orderOperationId } },
      }),
    );
  }

  const columns: Column<OrderOperation>[] = [
    { key: 'no', header: t('manufacturing:orders.operations.no'), align: 'end', cell: (row) => row.operationNo },
    { key: 'name', header: t('manufacturing:orders.operations.name'), cell: (row) => row.operationName },
    {
      key: 'workCenter',
      nowrap: true,
      header: t('manufacturing:orders.operations.workCenter'),
      cell: (row) => row.workCenterCode,
    },
    {
      key: 'minutes',
      header: t('manufacturing:orders.operations.minutes'),
      align: 'end',
      nowrap: true,
      cell: (row) =>
        t('manufacturing:orders.operations.setupAndRun', {
          setup: format.quantity(row.plannedSetupMinutes),
          run: format.quantity(row.plannedRunMinutes),
        }),
    },
    {
      key: 'status',
      header: t('manufacturing:orders.operations.status'),
      cell: (row) => <StatusBadge label={row.statusLabel} tone={operationTone(row.status)} />,
    },
    {
      key: 'operator',
      header: t('manufacturing:orders.operations.operator'),
      cell: (row) => (row.operatorId != null ? <EmployeeName id={row.operatorId} /> : '—'),
    },
    ...(writable
      ? [
          {
            key: 'actions',
            header: <span className="visually-hidden">{t('manufacturing:orders.operations.actions')}</span>,
            align: 'end' as const,
            cell: (row: OrderOperation) =>
              canStart.has(row.orderOperationId) ? (
                <ConfirmButton
                  variant="ghost"
                  confirmVariant="primary"
                  disabled={locked}
                  title={t('manufacturing:orders.operations.startTitle', {
                    no: row.operationNo,
                    name: row.operationName,
                  })}
                  message={t('manufacturing:orders.operations.startMessage')}
                  onConfirm={() => act(row, 'start')}
                >
                  {t('manufacturing:orders.operations.start')}
                </ConfirmButton>
              ) : canComplete.has(row.orderOperationId) ? (
                <ConfirmButton
                  variant="ghost"
                  confirmVariant="primary"
                  disabled={locked}
                  title={t('manufacturing:orders.operations.completeTitle', {
                    no: row.operationNo,
                    name: row.operationName,
                  })}
                  message={t('manufacturing:orders.operations.completeMessage')}
                  onConfirm={() => act(row, 'complete')}
                >
                  {t('manufacturing:orders.operations.complete')}
                </ConfirmButton>
              ) : null,
          },
        ]
      : []),
  ];

  return (
    <Section title={t('manufacturing:orders.operations.title')} description={t('manufacturing:orders.operations.note')}>
      {operations.length === 0 ? (
        <p className="ui-state">{t('manufacturing:orders.operations.empty')}</p>
      ) : (
        <DataTable
          caption={t('manufacturing:orders.operations.title')}
          columns={columns}
          rows={operations}
          rowKey={(row) => row.orderOperationId}
        />
      )}
      {showsSave(save.status, 'operations', latest) && <SaveBar save={save} />}
    </Section>
  );
}
