import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { Save } from '@/shared/api/saves';
import { EmployeeField } from './EmployeeField';
import { FormDialog } from './FormDialog';
import type { HandOverRequest, ShipmentDocument } from './values';

/** Makes someone else responsible for a prepared shipment: only they can complete it then. */
export function HandOverShipment({
  document,
  save,
  blocked,
  onSubmit,
  onClose,
}: {
  document: ShipmentDocument;
  save: Save<unknown>;
  blocked: boolean;
  onSubmit: (request: HandOverRequest) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const pending = save.pending?.body as HandOverRequest | undefined;
  const [employeeId, setEmployeeId] = useState(String(pending?.responsibleEmployeeId ?? ''));
  const [error, setError] = useState<string>();
  return (
    <FormDialog
      title={t('sales:shipments.handOverTitle', { number: document.shipmentNumber })}
      save={save}
      submitLabel={t('sales:shipments.handOver')}
      blocked={blocked}
      onSubmit={() => {
        setError(employeeId ? undefined : t('shared:fields.required'));
        if (employeeId) onSubmit({ responsibleEmployeeId: Number(employeeId) });
      }}
      onClose={onClose}
    >
      <EmployeeField
        value={employeeId}
        onChange={(event) => setEmployeeId(event.target.value)}
        except={document.responsibleEmployeeId}
        error={error ?? save.fieldErrors.responsibleEmployeeId}
      />
    </FormDialog>
  );
}
