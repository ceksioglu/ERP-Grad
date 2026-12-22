import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { TextField } from '@/shared/ui';
import { FormDialog } from './FormDialog';
import type { ReverseRequest, ShipmentDocument } from './values';

/** Takes back a whole shipment that nothing was invoiced for (SAL-17). The same goods go back where they left from. */
export function ReverseShipment({
  document,
  from,
  save,
  blocked,
  onSubmit,
  onClose,
}: {
  document: ShipmentDocument;
  /** The location's code. */
  from: string;
  save: Save<unknown>;
  blocked: boolean;
  onSubmit: (request: ReverseRequest) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const pending = save.pending?.body as ReverseRequest | undefined;
  const [reason, setReason] = useState(pending?.reason ?? '');
  const [error, setError] = useState<string>();
  return (
    <FormDialog
      title={t('sales:shipments.reverseTitle', { number: document.shipmentNumber })}
      save={save}
      submitLabel={t('sales:shipments.reverse')}
      blocked={blocked}
      onSubmit={() => {
        const found = reason.trim() ? undefined : t('shared:fields.required');
        setError(found);
        if (!found) onSubmit({ reason: reason.trim() });
      }}
      onClose={onClose}
    >
      <p>{t('sales:shipments.reverseMessage', { location: from })}</p>
      <TextField
        label={t('sales:shipments.reason')}
        value={reason}
        onChange={(event) => setReason(event.target.value)}
        maxLength={500}
        error={error ?? save.fieldErrors.reason}
      />
    </FormDialog>
  );
}
