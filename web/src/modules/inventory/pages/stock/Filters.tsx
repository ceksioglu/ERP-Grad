import { useTranslation } from 'react-i18next';
import { SelectField } from '@/shared/ui';
import { useAllItems, useAllLocations } from './queries';

/** A location to filter by; empty for all. Retired locations are listed too. */
export function LocationFilter({ value, onChange }: { value: string; onChange: (value: string) => void }) {
  const { t } = useTranslation();
  const locations = useAllLocations();
  return (
    <SelectField
      label={t('inventory:fields.location')}
      value={value}
      onChange={(event) => onChange(event.target.value)}
      placeholder={t('inventory:allLocations')}
      options={(locations.data?.items ?? []).map((location) => ({
        value: String(location.locationId),
        label: `${location.locationCode} – ${location.locationName}`,
      }))}
    />
  );
}

/** An item to filter by; empty for all. Retired items are listed too. */
export function ItemFilter({ value, onChange }: { value: string; onChange: (value: string) => void }) {
  const { t } = useTranslation();
  const items = useAllItems();
  return (
    <SelectField
      label={t('inventory:fields.item')}
      value={value}
      onChange={(event) => onChange(event.target.value)}
      placeholder={t('inventory:allItems')}
      options={(items.data?.items ?? []).map((item) => ({
        value: String(item.itemId),
        label: `${item.itemCode} – ${item.itemName}`,
      }))}
    />
  );
}
