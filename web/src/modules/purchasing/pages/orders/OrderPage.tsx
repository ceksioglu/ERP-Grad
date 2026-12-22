import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { DataTable, LinkButton, PageHeader, QueryView, SaveBar, Section, StatusBadge, type Column } from '@/shared/ui';
import { Action } from '../../common/Action';
import {
  purchasingKeys,
  settled,
  useInvoices,
  useNames,
  useOrder,
  useReceipts,
  type InvoiceSummary,
  type Order,
  type ReceiptSummary,
} from '../../common/queries';
import { statusTone } from '../../common/status';

type Line = Order['lines'][number];

/**
 * Whether Cancel may show: only once both lists have loaded for this order (not a placeholder from another order,
 * not failed) and prove there are no receipts and no live invoice, all invoices fitting on the page that was read.
 * While anything is loading, failed or unproven, Cancel stays hidden; the API would refuse it anyway.
 */
function canCancel(receipts: ReturnType<typeof useReceipts>, invoices: ReturnType<typeof useInvoices>): boolean {
  if (!settled(receipts) || !settled(invoices)) return false;
  const found = invoices.data!;
  return (
    receipts.data!.total === 0 &&
    found.items.length === found.total &&
    found.items.every((invoice) => invoice.status === 'CANCELLED')
  );
}

/** One order: its lines with what was received, its status changes, and its receipts and invoices. */
export function OrderPage() {
  const id = Number(useParams().id);
  const order = useOrder(id);
  return (
    <QueryView query={order}>{(details) => <OrderDetails details={details} blocked={!settled(order)} />}</QueryView>
  );
}

function OrderDetails({ details, blocked }: { details: Order; blocked: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const canWrite = useCan('Write.Purchasing');
  const id = details.orderId;
  const no = details.orderNo;
  const action = useSave({ id: `purchasing.order.${id}.action`, refresh: [purchasingKeys.all] });
  const path = { params: { path: { id } } };
  const money = (value: number | null | undefined) => format.money(value, details.currencyCode);
  const open = details.status === 'APPROVED' || details.status === 'SENT';
  // The API refuses to cancel an order with receipts or live invoices; the same lists are shown below.
  const receipts = useReceipts({ orderId: id, page: 1, pageSize: 200 });
  const invoices = useInvoices({ orderId: id, page: 1, pageSize: 200 });
  const cancellable = canCancel(receipts, invoices);

  const columns: Column<Line>[] = [
    { key: 'lineNo', header: '#', align: 'end', cell: (row) => row.lineNo },
    { key: 'item', header: t('purchasing:lines.item'), cell: (row) => `${row.itemCode} – ${row.itemName}` },
    {
      key: 'quantity',
      header: t('purchasing:lines.quantity'),
      align: 'end',
      cell: (row) => format.quantity(row.quantity),
    },
    {
      key: 'price',
      header: t('purchasing:orders.fields.unitPrice'),
      align: 'end',
      cell: (row) => money(row.unitPrice),
    },
    { key: 'net', header: t('purchasing:orders.fields.netAmount'), align: 'end', cell: (row) => money(row.netAmount) },
    {
      key: 'received',
      header: t('purchasing:orders.fields.received'),
      align: 'end',
      cell: (row) => format.quantity(row.receivedQuantity),
    },
    {
      key: 'open',
      header: t('purchasing:orders.fields.open'),
      align: 'end',
      cell: (row) => format.quantity(row.openQuantity),
    },
  ];

  const actions = canWrite && (
    <>
      {open && (
        <LinkButton to={`/purchasing/receipts/new?orderId=${id}`} variant="primary">
          {t('purchasing:receipts.new')}
        </LinkButton>
      )}
      {details.status === 'DRAFT' && (
        <Action
          save={action}
          blocked={blocked}
          variant="primary"
          title={t('purchasing:orders.approveTitle', { no })}
          message={t('purchasing:orders.approveMessage')}
          request={() => saveRequest('post', '/api/purchase-orders/{id}/approve', path)}
        >
          {t('purchasing:actions.approve')}
        </Action>
      )}
      {details.status === 'APPROVED' && (
        <Action
          save={action}
          blocked={blocked}
          title={t('purchasing:orders.sendTitle', { no })}
          message={t('purchasing:orders.sendMessage')}
          request={() => saveRequest('post', '/api/purchase-orders/{id}/send', path)}
        >
          {t('purchasing:orders.send')}
        </Action>
      )}
      {open && (
        <Action
          save={action}
          blocked={blocked}
          title={t('purchasing:orders.closeTitle', { no })}
          message={t('purchasing:orders.closeMessage')}
          request={() => saveRequest('post', '/api/purchase-orders/{id}/close', path)}
        >
          {t('purchasing:orders.close')}
        </Action>
      )}
      {(details.status === 'DRAFT' || open) && cancellable && (
        <Action
          save={action}
          blocked={blocked}
          variant="danger"
          title={t('purchasing:orders.cancelTitle', { no })}
          message={t('purchasing:orders.cancelMessage')}
          request={() => saveRequest('post', '/api/purchase-orders/{id}/cancel', path)}
        >
          {t('purchasing:actions.cancel')}
        </Action>
      )}
    </>
  );

  return (
    <div className="ui-stack">
      <PageHeader
        title={t('purchasing:orders.one', { no })}
        description={<StatusBadge label={details.statusLabel ?? details.status} tone={statusTone(details.status)} />}
        back=".."
        actions={actions}
      />
      {action.status !== 'idle' && <SaveBar save={action} />}
      <dl className="ui-card ui-details">
        <dt>{t('purchasing:fields.supplier')}</dt>
        <dd>{details.supplierName}</dd>
        <dt>{t('purchasing:orders.fields.orderedOn')}</dt>
        <dd>{format.date(details.orderedOn)}</dd>
        <dt>{t('purchasing:orders.fields.expectedOn')}</dt>
        <dd>{format.date(details.expectedOn)}</dd>
        <dt>{t('purchasing:orders.fields.paymentTermsDays')}</dt>
        <dd>{details.paymentTermsDays}</dd>
        <dt>{t('purchasing:orders.fields.netAmount')}</dt>
        <dd>{money(details.netAmount)}</dd>
        {details.notes && (
          <>
            <dt>{t('purchasing:fields.notes')}</dt>
            <dd>{details.notes}</dd>
          </>
        )}
      </dl>
      <Section title={t('purchasing:lines.title')}>
        <DataTable
          caption={t('purchasing:lines.title')}
          columns={columns}
          rows={details.lines}
          rowKey={(row) => row.orderLineId}
        />
      </Section>
      <OrderReceipts orderId={id} />
      <OrderInvoices
        orderId={id}
        canRecord={canWrite && details.status !== 'DRAFT' && details.status !== 'CANCELLED'}
      />
    </div>
  );
}

function OrderReceipts({ orderId }: { orderId: number }) {
  const { t } = useTranslation();
  const format = useFormat();
  const names = useNames();
  const receipts = useReceipts({ orderId, page: 1, pageSize: 200 });
  const columns: Column<ReceiptSummary>[] = [
    {
      key: 'no',
      header: t('purchasing:receipts.fields.no'),
      nowrap: true,
      cell: (row) => <Link to={`/purchasing/receipts/${row.receiptId}`}>{row.receiptNo}</Link>,
    },
    { key: 'id', header: t('purchasing:receipts.fields.id'), align: 'end', cell: (row) => row.receiptId },
    { key: 'note', header: t('purchasing:receipts.fields.deliveryNoteNo'), cell: (row) => row.deliveryNoteNo },
    {
      key: 'location',
      header: t('purchasing:receipts.fields.location'),
      cell: (row) => names.location(row.locationId),
    },
    {
      key: 'on',
      header: t('purchasing:receipts.fields.receivedOn'),
      nowrap: true,
      cell: (row) => format.date(row.receivedOn),
    },
  ];
  return (
    <Section title={t('purchasing:receipts.title')}>
      <QueryView query={receipts} isEmpty={(page) => page.total === 0} empty={t('purchasing:orders.noReceipts')}>
        {(page) => (
          <DataTable
            caption={t('purchasing:receipts.title')}
            columns={columns}
            rows={page.items}
            rowKey={(row) => row.receiptId}
          />
        )}
      </QueryView>
    </Section>
  );
}

function OrderInvoices({ orderId, canRecord }: { orderId: number; canRecord: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const invoices = useInvoices({ orderId, page: 1, pageSize: 200 });
  const columns: Column<InvoiceSummary>[] = [
    {
      key: 'no',
      header: t('purchasing:invoices.fields.no'),
      nowrap: true,
      cell: (row) => <Link to={`/purchasing/invoices/${row.invoiceId}`}>{row.invoiceNo}</Link>,
    },
    {
      key: 'issuedOn',
      header: t('purchasing:invoices.fields.issuedOn'),
      nowrap: true,
      cell: (row) => format.date(row.issuedOn),
    },
    {
      key: 'total',
      header: t('purchasing:invoices.fields.total'),
      align: 'end',
      cell: (row) => format.money(row.totalAmount, row.currencyCode),
    },
    {
      key: 'balance',
      header: t('purchasing:invoices.fields.balanceDue'),
      align: 'end',
      cell: (row) => format.money(row.balanceDue, row.currencyCode),
    },
    {
      key: 'status',
      header: t('purchasing:fields.status'),
      cell: (row) => <StatusBadge label={row.statusLabel ?? row.status} tone={statusTone(row.status)} />,
    },
  ];
  return (
    <Section
      title={t('purchasing:invoices.title')}
      actions={
        canRecord && (
          <LinkButton to={`/purchasing/invoices/new?orderId=${orderId}`}>{t('purchasing:invoices.new')}</LinkButton>
        )
      }
    >
      <QueryView query={invoices} isEmpty={(page) => page.total === 0} empty={t('purchasing:orders.noInvoices')}>
        {(page) => (
          <DataTable
            caption={t('purchasing:invoices.title')}
            columns={columns}
            rows={page.items}
            rowKey={(row) => row.invoiceId}
          />
        )}
      </QueryView>
    </Section>
  );
}
