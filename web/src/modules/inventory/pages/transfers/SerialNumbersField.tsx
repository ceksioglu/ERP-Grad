import type { UseQueryResult } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { useFormat } from '@/shared/format';
import { CheckboxGroup, QueryView } from '@/shared/ui';
import type { Unit } from './values';

/**
 * Which units of a serial-numbered item move (INV-9): one tick each, and the quantity is how many are ticked. Only units
 * known to be at the location are offered; `onHand` is its stock, to say so when some of it can't be.
 */
export function SerialNumbersField({
  units,
  chosen,
  onChange,
  onHand,
  unitLabel,
  locked,
  error,
}: {
  units: UseQueryResult<Unit[], Error>;
  chosen: string[];
  onChange: (serials: string[]) => void;
  onHand: number | undefined;
  unitLabel: string;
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
        // answer, that save may be what moved it.
        const gone = chosen.filter((serial) => !here.some((unit) => unit.serialNumber === serial));
        return (
          <CheckboxGroup
            label={t('inventory:transfers.serials')}
            hint={[
              t('inventory:transfers.serialsChosen', { quantity: format.quantity(chosen.length, unitLabel) }),
              unnamed > 0 && t('inventory:transfers.serialsUnknown', { quantity: format.quantity(unnamed, unitLabel) }),
            ]
              .filter(Boolean)
              .join(' ')}
            empty={t('inventory:transfers.serialsEmpty')}
            options={[
              ...gone.map((serial) => ({
                value: serial,
                label: locked ? serial : t('inventory:transfers.serialGone', { serial }),
              })),
              ...here.map((unit) => ({
                value: unit.serialNumber,
                label: t('inventory:transfers.serialSince', {
                  serial: unit.serialNumber,
                  date: format.date(unit.locatedSince),
                }),
              })),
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
