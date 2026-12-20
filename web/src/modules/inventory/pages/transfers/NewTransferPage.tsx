import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { parseDecimal, useFormat } from '@/shared/format';
import { Button, DateField, NumberField, PageHeader, QueryView, SaveBar, SelectField, TextField } from '@/shared/ui';
import { stockKeys, useAllItems, useAllLocations } from '../stock/queries';
import { codeAndName, tooPrecise, type Item, type Location } from '../stock/values';
import { useItemStock } from './queries';
import { transferValues, type Transfer, type TransferRequest, type TransferValues } from './values';

type Errors = Partial<Record<keyof TransferValues, string>>;

/**
 * Moves stock of one item from one location to another (INV-8). Each "from" location shows what it holds of the item
 * now. After a reload with a save pending, the form comes back with what was being sent.
 */
export function NewTransferPage() {
  const { t } = useTranslation();
  const canWrite = useCan('Write.Inventory');
  const items = useAllItems();
  const locations = useAllLocations();

  if (!canWrite) return <Navigate to=".." replace />;
  return (
    <div className="ui-stack">
      <PageHeader title={t('inventory:transfers.newTitle')} back=".." />
      <QueryView query={items}>
        {(itemPage) => (
          <QueryView query={locations}>
            {(locationPage) => <TransferForm items={itemPage.items} locations={locationPage.items} />}
          </QueryView>
        )}
      </QueryView>
    </div>
  );
}

function TransferForm({ items, locations }: { items: Item[]; locations: Location[] }) {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const save = useSave<Transfer>({
    id: 'inventory.transfer.new',
    refresh: [stockKeys.all],
    onSaved: (created) => void navigate(`../${created.transferId}`, { replace: true }),
  });
  const [values, setValues] = useState(() => transferValues(save.pending?.body as TransferRequest | undefined, format));
  const [errors, setErrors] = useState<Errors>({});
  const item = items.find((one) => String(one.itemId) === values.itemId);
  const onHand = useItemStock(item?.itemId);

  const open = locations.filter((location) => location.isActive);
  const change = (field: keyof TransferValues) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  function submit(event: FormEvent) {
    event.preventDefault();
    const found: Errors = {};
    if (!values.itemId) found.itemId = t('shared:fields.required');
    if (!values.fromLocationId) found.fromLocationId = t('shared:fields.required');
    if (!values.toLocationId) found.toLocationId = t('shared:fields.required');
    else if (values.toLocationId === values.fromLocationId) found.toLocationId = t('inventory:transfers.sameLocation');
    const quantity = parseDecimal(values.quantity);
    if (quantity === null) found.quantity = t('shared:fields.required');
    else if (Number.isNaN(quantity)) found.quantity = t('shared:fields.number');
    else if (quantity <= 0) found.quantity = t('inventory:errors.positive');
    else if (tooPrecise(quantity)) found.quantity = t('inventory:errors.decimals');
    setErrors(found);
    if (Object.keys(found).length > 0) return;

    const body: TransferRequest = {
      itemId: Number(values.itemId),
      fromLocationId: Number(values.fromLocationId),
      toLocationId: Number(values.toLocationId),
      quantity: quantity!,
      movedOn: values.movedOn || null,
      note: values.note.trim() || null,
    };
    void save.save(saveRequest('post', '/api/stock/transfers', { params: {}, body }));
  }

  const api = save.fieldErrors;
  return (
    <form className="ui-card ui-stack" onSubmit={submit} noValidate>
      <fieldset disabled={save.locked} className="ui-form">
        <SelectField
          label={t('inventory:fields.item')}
          value={values.itemId}
          onChange={change('itemId')}
          options={items.map((one) => ({
            value: String(one.itemId),
            // A retired item can still have stock to move, as it can still be counted.
            label: one.isActive
              ? codeAndName(one.itemCode, one.itemName)
              : t('inventory:retired', { name: codeAndName(one.itemCode, one.itemName) }),
          }))}
          placeholder={t('inventory:chooseItem')}
          error={errors.itemId ?? api.itemId}
        />
        <SelectField
          label={t('inventory:transfers.from')}
          hint={item ? t('inventory:transfers.fromHint') : undefined}
          value={values.fromLocationId}
          onChange={change('fromLocationId')}
          options={open.map((one) => {
            const name = codeAndName(one.locationCode, one.locationName);
            const held = onHand.data?.get(one.locationId) ?? 0;
            return {
              value: String(one.locationId),
              label:
                item && onHand.data
                  ? t('inventory:transfers.withStock', {
                      location: name,
                      quantity: format.quantity(held, item.unitLabel),
                    })
                  : name,
            };
          })}
          placeholder={t('inventory:chooseLocation')}
          error={errors.fromLocationId ?? api.fromLocationId}
        />
        <SelectField
          label={t('inventory:transfers.to')}
          value={values.toLocationId}
          onChange={change('toLocationId')}
          options={open.map((one) => ({
            value: String(one.locationId),
            label: codeAndName(one.locationCode, one.locationName),
          }))}
          placeholder={t('inventory:chooseLocation')}
          error={errors.toLocationId ?? api.toLocationId}
        />
        <NumberField
          label={t('inventory:fields.quantity')}
          hint={item ? t('inventory:inUnit', { unit: item.unitLabel }) : undefined}
          value={values.quantity}
          onChange={change('quantity')}
          error={errors.quantity ?? api.quantity}
        />
        <DateField
          label={t('inventory:transfers.movedOn')}
          hint={t('inventory:dayHint')}
          optional
          value={values.movedOn}
          onChange={change('movedOn')}
          error={api.movedOn}
        />
        <TextField
          label={t('inventory:transfers.note')}
          hint={t('inventory:transfers.noteHint')}
          optional
          value={values.note}
          onChange={change('note')}
          maxLength={500}
          error={api.note}
        />
      </fieldset>
      <SaveBar save={save}>
        <Button type="submit" variant="primary" disabled={save.locked}>
          {t('inventory:transfers.create')}
        </Button>
      </SaveBar>
    </form>
  );
}
