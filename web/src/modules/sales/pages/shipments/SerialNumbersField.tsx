import type { UseQueryResult } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { useFormat } from '@/shared/format';
import { CheckboxGroup, QueryView } from '@/shared/ui';
import type { Unit } from './values';

/**
 * Which units of a serial-numbered item leave (SAL-16): one tick each, and the quantity is how many are ticked. Only
 * units recorded at the shipment's location are offered; `onHand` is its stock, to say so when some of it isn't.
 */
export function SerialNumbersField({
  units,
  chosen,
  onChange,
  prepared,
  onHand,
  unitLabel,
  locked,
  error,
}: {
  units: UseQueryResult<Unit[], Error>;
  chosen: string[];
  onChange: (serials: string[]) => void;
  /** How many were prepared: the most that can leave. */
  prepared: number;
  onHand: number | undefined;
  unitLabel: string | undefined;
  locked: boolean;
  error?: string;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  return (
    <QueryView query={units}>
      {(here) => {
        const unnamed = (onHand ?? 0) - here.length;
        // A chosen unit that has left since stays listed, so it can be seen and unticked. While a save waits for its
        // answer, that save may be what shipped it.
        const gone = chosen.filter((serial) => !here.some((unit) => unit.serialNumber === serial));
        return (
          <CheckboxGroup
            label={t('sales:shipments.serials')}
            hint={[
              t('sales:shipments.serialsChosen', {
                chosen: format.quantity(chosen.length),
                prepared: format.quantity(prepared, unitLabel),
              }),
              unnamed > 0 && t('sales:shipments.serialsUnknown', { quantity: format.quantity(unnamed, unitLabel) }),
            ]
              .filter(Boolean)
              .join(' ')}
            empty={t('sales:shipments.serialsEmpty')}
            options={[
              ...gone.map((serial) => ({
                value: serial,
                label: locked ? serial : t('sales:shipments.serialGone', { serial }),
              })),
              ...here.map((unit) => ({ value: unit.serialNumber, label: unit.serialNumber })),
            ]}
            values={chosen}
            onChange={onChange}
            error={error}
          />
        );
      }}
    </QueryView>
  );
}
