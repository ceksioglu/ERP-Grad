import { useQuery } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import { api, read } from '@/shared/api/client';
import { ApiError } from '@/shared/api/problems';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { Button, LinkButton, PageHeader, QueryView, StatusBadge, TextField } from '@/shared/ui';

import { shipmentLabelPath } from '../shipments/values';

function id(value: string): number | null {
  if (!/^\d+$/.test(value.trim())) return null;
  const parsed = Number(value);
  return Number.isInteger(parsed) && parsed >= 1 && parsed <= 2_147_483_647 ? parsed : null;
}

function LookupForm({
  initialOrder,
  initialDocument,
  onLookup,
}: {
  initialOrder: string;
  initialDocument: string;
  onLookup: (orderId: number, documentId: number) => void;
}) {
  const { t } = useTranslation('sales', { keyPrefix: 'shipmentDocument' });
  const [order, setOrder] = useState(initialOrder);
  const [document, setDocument] = useState(initialDocument);
  const [tried, setTried] = useState(false);

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setTried(true);
    const orderId = id(order);
    const documentId = id(document);
    if (orderId !== null && documentId !== null) onLookup(orderId, documentId);
  }

  return (
    <form onSubmit={submit} className="ui-filters" noValidate>
      <TextField
        label={t('orderId')}
        inputMode="numeric"
        value={order}
        onChange={(event) => setOrder(event.target.value)}
        error={tried && id(order) === null ? t('invalid') : undefined}
      />
      <TextField
        label={t('documentId')}
        inputMode="numeric"
        value={document}
        onChange={(event) => setDocument(event.target.value)}
        error={tried && id(document) === null ? t('invalid') : undefined}
      />
      <Button type="submit" variant="primary">
        {t('lookup')}
      </Button>
    </form>
  );
}

function ShipmentDocumentResult({ orderId, documentId }: { orderId: number; documentId: number }) {
  const { t, i18n } = useTranslation('sales', { keyPrefix: 'shipmentDocument' });
  const { t: labelText } = useTranslation('sales', { keyPrefix: 'shipmentLabel' });
  const format = useFormat();
  const canWrite = useCan('Write.Sales');
  const query = useQuery({
    queryKey: ['sales', 'shipment-document', orderId, documentId, i18n.language],
    queryFn: ({ signal }) =>
      read(
        (signal) =>
          api.GET('/api/sales-orders/{orderId}/shipment-documents/{documentId}', {
            params: { path: { orderId, documentId } },
            signal,
          }),
        signal,
      ),
    retry: false,
  });

  if (query.error instanceof ApiError && query.error.problem.status === 404) {
    return (
      <p role="status" className="ui-state">
        {t('notFound')}
      </p>
    );
  }

  return (
    <QueryView query={query}>
      {(doc) => {
        if (!doc || doc.orderId !== orderId || doc.documentId !== documentId) {
          return (
            <p role="status" className="ui-state">
              {t('unavailable')}
            </p>
          );
        }

        const completed = doc.shipmentId != null;
        const status = doc.isReversed ? 'reversed' : completed ? 'completed' : 'prepared';
        return (
          <section className="ui-stack">
            <h2>{doc.shipmentNumber}</h2>
            <dl>
              <dt>{t('number')}</dt>
              <dd>{doc.shipmentNumber}</dd>
              <dt>{t('orderId')}</dt>
              <dd>{doc.orderId}</dd>
              <dt>{t('documentId')}</dt>
              <dd>{doc.documentId}</dd>
              <dt>{t('orderLineId')}</dt>
              <dd>{doc.orderLineId}</dd>
              <dt>{t('locationId')}</dt>
              <dd>{doc.locationId}</dd>
              <dt>{t('responsible')}</dt>
              <dd>{doc.responsibleEmployeeId}</dd>
              <dt>{t('status')}</dt>
              <dd>
                <StatusBadge label={t(status)} tone={status === 'completed' ? 'success' : 'neutral'} />
              </dd>
              <dt>{t('preparedQuantity')}</dt>
              <dd>{format.quantity(doc.preparedQuantity)}</dd>
              <dt>{t('postedShipmentId')}</dt>
              <dd>{doc.shipmentId ?? t('pending')}</dd>
              {completed && (
                <>
                  <dt>{t('actualQuantity')}</dt>
                  <dd>{format.quantity(doc.actualQuantity)}</dd>
                  <dt>{t('completedOn')}</dt>
                  <dd>{format.date(doc.completedOn)}</dd>
                </>
              )}
            </dl>
            {canWrite && !completed && !doc.isReversed && query.fetchStatus === 'idle' && (
              <LinkButton to={shipmentLabelPath(orderId, documentId)}>{labelText('open')}</LinkButton>
            )}
            <Button onClick={() => void query.refetch()} busy={query.isFetching}>
              {t('refresh')}
            </Button>
          </section>
        );
      }}
    </QueryView>
  );
}

/** Exact order/document lookup; this screen never prepares, reassigns or posts a shipment. */
export function ShipmentDocumentPage() {
  const { t } = useTranslation('sales', { keyPrefix: 'shipmentDocument' });
  const [params, setParams] = useSearchParams();
  const initialOrder = params.get('orderId') ?? '';
  const initialDocument = params.get('documentId') ?? '';
  const orderId = id(initialOrder);
  const documentId = id(initialDocument);
  return (
    <div className="ui-stack">
      <PageHeader title={t('title')} description={t('description')} />
      <LookupForm
        key={JSON.stringify([initialOrder, initialDocument])}
        initialOrder={initialOrder}
        initialDocument={initialDocument}
        onLookup={(orderId, documentId) => setParams({ orderId: String(orderId), documentId: String(documentId) })}
      />
      {orderId !== null && documentId !== null ? (
        <ShipmentDocumentResult orderId={orderId} documentId={documentId} />
      ) : (
        <p className="ui-state">{t('idle')}</p>
      )}
    </div>
  );
}
