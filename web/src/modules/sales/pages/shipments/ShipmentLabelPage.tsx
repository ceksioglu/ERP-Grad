import { useQuery } from '@tanstack/react-query';
import { useEffect, useRef, useState } from 'react';
import { createPortal, flushSync } from 'react-dom';
import { useTranslation } from 'react-i18next';
import { Navigate, useParams } from 'react-router';
import { api, read } from '@/shared/api/client';
import { useCan, useSession } from '@/shared/api/session';
import { Button, PageHeader, QueryView } from '@/shared/ui';
import './shipment-label.css';

function parseId(value: string | undefined): number | null {
  if (!value || !/^\d+$/.test(value)) return null;
  const id = Number(value);
  return Number.isInteger(id) && id >= 1 && id <= 2_147_483_647 ? id : null;
}

/** Printing is a Sales/Admin preparation action, not a stock posting or dispatch authorization. */
export function ShipmentLabelPage() {
  const { id, documentId: documentParam } = useParams();
  const orderId = parseId(id);
  const documentId = parseId(documentParam);
  const canWrite = useCan('Write.Sales');
  const session = useSession();
  const { t } = useTranslation('sales', { keyPrefix: 'shipmentLabel' });
  if (!canWrite || !session.user) return <Navigate to="/sales/shipment-documents" replace />;
  if (orderId === null || documentId === null)
    return (
      <p className="ui-state" role="status">
        {t('unavailable')}
      </p>
    );
  return (
    <VerifiedShipmentLabel
      key={`${session.user.userId}:${orderId}:${documentId}`}
      orderId={orderId}
      documentId={documentId}
    />
  );
}

function VerifiedShipmentLabel({ orderId, documentId }: { orderId: number; documentId: number }) {
  const { t } = useTranslation('sales', { keyPrefix: 'shipmentLabel' });
  const session = useSession();
  const active = useRef(true);
  const sending = useRef(false);
  const cleanupTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  const [checking, setChecking] = useState(false);
  const [printTicket, setPrintTicket] = useState<string>();
  useEffect(() => {
    active.current = true;
    const clear = () => {
      clearTimeout(cleanupTimer.current);
      setPrintTicket(undefined);
    };
    window.addEventListener('afterprint', clear);
    return () => {
      active.current = false;
      clearTimeout(cleanupTimer.current);
      window.removeEventListener('afterprint', clear);
    };
  }, []);
  const query = useQuery({
    queryKey: ['sales', 'shipment-label', session.user?.userId, orderId, documentId],
    queryFn: async ({ signal }) => {
      const [order, doc] = await Promise.all([
        read((signal) => api.GET('/api/sales-orders/{id}', { params: { path: { id: orderId } }, signal }), signal),
        read(
          (signal) =>
            api.GET('/api/sales-orders/{orderId}/shipment-documents/{documentId}', {
              params: { path: { orderId, documentId } },
              signal,
            }),
          signal,
        ),
      ]);
      // The API's number is authoritative, but must agree with the paired document ID and the order's line.
      // A completed/reversed shipment or a cancelled order remains readable elsewhere, never a new dispatch label.
      return order.orderId === orderId &&
        order.status === 'CONFIRMED' &&
        doc.orderId === orderId &&
        doc.documentId === documentId &&
        doc.shipmentId === null &&
        doc.isReversed === false &&
        doc.shipmentNumber === `SHP-${String(documentId).padStart(8, '0')}` &&
        order.lines.some((line) => line.orderLineId === doc.orderLineId)
        ? doc.shipmentNumber
        : null;
    },
    retry: false,
    gcTime: 0,
  });

  async function print() {
    if (sending.current || query.fetchStatus !== 'idle' || !query.isSuccess || !query.data) return;
    sending.current = true;
    setChecking(true);
    try {
      // Always read again at the point of requesting the label. A different number or state invalidates this print.
      const result = await query.refetch();
      if (!active.current || !result.isSuccess || !result.data || result.data !== query.data) return;
      flushSync(() => setPrintTicket(result.data!));
      try {
        window.print();
      } finally {
        // Normally afterprint clears the ticket. A short fallback after print() returns covers browsers without the event.
        clearTimeout(cleanupTimer.current);
        cleanupTimer.current = setTimeout(() => {
          if (active.current) setPrintTicket(undefined);
        }, 2000);
      }
    } finally {
      sending.current = false;
      if (active.current) {
        setChecking(false);
      }
    }
  }

  // Browser menu print must not use cached prepared data. A label exists for printing only after the explicit fresh check.
  const label = printTicket;
  return (
    <div className="ui-stack shipment-label-page">
      <PageHeader title={t('title')} description={t('description')} back={`/sales/orders/${orderId}`} />
      <QueryView query={query}>
        {(number) =>
          number ? (
            <>
              <section className="shipment-label-preview" aria-label={t('preview')}>
                <p>{t('heading')}</p>
                <strong>{number}</strong>
              </section>
              <p>{t('note')}</p>
              <Button
                variant="primary"
                busy={checking}
                disabled={query.fetchStatus !== 'idle'}
                onClick={() => void print()}
              >
                {t('print')}
              </Button>
            </>
          ) : (
            <p className="ui-state" role="status">
              {t('unavailable')}
            </p>
          )
        }
      </QueryView>
      {label &&
        createPortal(
          <div className="shipment-label-sheet" aria-hidden="true">
            <p>{t('heading')}</p>
            <strong>{label}</strong>
          </div>,
          document.body,
        )}
    </div>
  );
}
