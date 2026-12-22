import { useTranslation } from 'react-i18next';
import { useFormat } from '@/shared/format';
import { DataTable, QueryView, Section, type Column } from '@/shared/ui';
import type { Invoice } from '../invoices/values';
import { ItemName, ItemQuantity } from '../orders/names';
import type { Order } from '../orders/values';
import { useLocations } from '../shipments/queries';
import { useCreditNotes, useReturnedUnits } from './queries';
import type { CreditNote } from './values';

/** What the customer was credited on this invoice, with the goods that came back. Not there while there's nothing. */
export function CreditNotes({ invoice, order }: { invoice: Invoice; order: Order | undefined }) {
  const { t } = useTranslation();
  const format = useFormat();
  const notes = useCreditNotes(invoice.orderId, invoice.invoiceId);
  // While they are being read, only an invoice with a credit has any to wait for.
  if (notes.isSuccess ? notes.data.length === 0 : notes.isPending && invoice.creditedAmount === 0) return null;

  const columns: Column<CreditNote>[] = [
    { key: 'number', header: t('sales:returns.number'), nowrap: true, cell: (row) => row.creditNoteNo },
    { key: 'date', header: t('sales:returns.date'), nowrap: true, cell: (row) => format.date(row.issuedOn) },
    { key: 'reason', header: t('sales:returns.reason'), cell: (row) => row.reason },
    {
      key: 'goods',
      header: t('sales:returns.goods'),
      cell: (row) =>
        row.returns.length === 0
          ? t('sales:returns.noGoods')
          : row.returns.map((back) => <Returned key={back.returnId} back={back} invoice={invoice} order={order} />),
    },
    {
      key: 'subtotal',
      header: t('sales:invoices.subtotal'),
      align: 'end',
      cell: (row) => format.money(row.subtotalAmount, row.currencyCode),
    },
    {
      key: 'tax',
      header: t('sales:invoices.tax'),
      align: 'end',
      cell: (row) => format.money(row.taxAmount, row.currencyCode),
    },
  ];
  return (
    <Section title={t('sales:returns.creditNotes')}>
      <QueryView query={notes}>
        {(rows) => (
          <DataTable
            caption={t('sales:returns.creditNotes')}
            columns={columns}
            rows={rows}
            rowKey={(row) => row.creditNoteId}
          />
        )}
      </QueryView>
    </Section>
  );
}

function Returned({
  back,
  invoice,
  order,
}: {
  back: CreditNote['returns'][number];
  invoice: Invoice;
  order: Order | undefined;
}) {
  const { t } = useTranslation();
  const code = useLocations().data?.find((location) => location.locationId === back.locationId)?.locationCode;
  const line = invoice.lines.find((one) => one.orderLineId === back.orderLineId);
  const serialized = order?.lines.find((one) => one.orderLineId === back.orderLineId)?.progress?.isSerialized;
  return (
    <div>
      {line && <ItemQuantity itemId={line.itemId} value={back.quantity} />} {line && <ItemName id={line.itemId} />}
      {serialized && <SerialNumbers returnId={back.returnId} />}{' '}
      {t('sales:returns.into', { location: code ?? `#${back.locationId}` })}
    </div>
  );
}

function SerialNumbers({ returnId }: { returnId: number }) {
  const units = useReturnedUnits(returnId).data;
  return units ? <> ({units.map((unit) => unit.serialNumber).join(', ')})</> : null;
}
