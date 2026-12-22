import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, Navigate, useSearchParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { parseDecimal, useFormat } from '@/shared/format';
import {
  Button,
  DateField,
  Message,
  NumberField,
  PageHeader,
  QueryView,
  SaveBar,
  Section,
  SelectField,
  TextField,
} from '@/shared/ui';
import { stockKeys, useAllItems, useAllLocations } from '../stock/queries';
import { codeAndName, idFilter, tooPrecise, type Item, type Location } from '../stock/values';
import { useRecorded } from './queries';
import {
  countDifference,
  countValues,
  signedDifference,
  type CountRequest,
  type CountResult,
  type CountValues,
} from './values';

type Errors = Partial<Record<keyof CountValues, string>>;

/**
 * Records a stock count: one item at one location. The difference from what the system holds on that day is posted
 * as a count surplus or shortage (INV-8). "Count" on a stock-on-hand row opens it with that location and item.
 */
export function CountPage() {
  const { t } = useTranslation();
  const canWrite = useCan('Write.Inventory');
  const [search] = useSearchParams();
  const items = useAllItems();
  const locations = useAllLocations();

  if (!canWrite) return <Navigate to="/inventory/stock" replace />;
  return (
    <div className="ui-stack">
      <PageHeader title={t('inventory:count.title')} description={t('inventory:count.description')} />
      <QueryView query={items}>
        {(itemPage) => (
          <QueryView query={locations}>
            {(locationPage) => (
              // A new address (another row's Count) starts a new count.
              <Count key={search.toString()} items={itemPage.items} locations={locationPage.items} />
            )}
          </QueryView>
        )}
      </QueryView>
    </div>
  );
}

function Count({ items, locations }: { items: Item[]; locations: Location[] }) {
  const { t } = useTranslation();
  const format = useFormat();
  const [search] = useSearchParams();
  // CORE-11: stock counts leave serial-numbered items alone. Retired items can still be counted, to clear their stock.
  const countable = items.filter((item) => !item.isSerialized);
  const open = locations.filter((location) => location.isActive);

  const [result, setResult] = useState<CountResult | null>(null);
  const save = useSave<CountResult>({
    id: 'inventory.count',
    refresh: [stockKeys.all],
    onSaved: (answer) => {
      setResult(answer);
      // The next count is usually the next item on the same shelf.
      setValues((previous) => ({ ...previous, itemId: '', counted: '' }));
    },
  });
  const pendingBody = save.pending?.body as CountRequest | undefined;
  // The item and location a Count link names, whether or not they can be counted.
  const linked = {
    item: items.find((one) => one.itemId === idFilter(search.get('itemId') ?? '')),
    location: locations.find((one) => one.locationId === idFilter(search.get('locationId') ?? '')),
  };
  const fromAddress = { locationId: linked.location?.locationId, itemId: linked.item?.itemId };
  const [values, setValues] = useState(() => countValues(pendingBody ?? fromAddress, format));
  const [errors, setErrors] = useState<Errors>({});
  // The request behind the result: the one sent last, or the one a reload found waiting for Retry.
  const [sent, setSent] = useState<CountRequest | undefined>(pendingBody);

  const item = countable.find((one) => String(one.itemId) === values.itemId);
  const location = open.find((one) => String(one.locationId) === values.locationId);

  const change = (field: keyof CountValues) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  function submit(event: FormEvent) {
    event.preventDefault();
    const found: Errors = {};
    if (!values.locationId) found.locationId = t('shared:fields.required');
    if (!values.itemId) found.itemId = t('shared:fields.required');
    const counted = parseDecimal(values.counted);
    if (counted === null) found.counted = t('shared:fields.required');
    else if (Number.isNaN(counted)) found.counted = t('shared:fields.number');
    else if (counted < 0) found.counted = t('inventory:errors.negative');
    else if (tooPrecise(counted)) found.counted = t('inventory:errors.decimals');
    if (!values.reason.trim()) found.reason = t('shared:fields.required');
    setErrors(found);
    if (Object.keys(found).length > 0) return;

    const body: CountRequest = {
      locationId: Number(values.locationId),
      itemId: Number(values.itemId),
      countedQuantity: counted!,
      countedOn: values.countedOn || null,
      reason: values.reason.trim(),
    };
    setSent(body);
    setResult(null);
    void save.save(saveRequest('post', '/api/stock/adjustments', { params: {}, body }));
  }

  // A link to something that can't be counted says so, instead of opening a form with that field empty.
  const refusal =
    (search.get('itemId') && !linked.item) || (search.get('locationId') && !linked.location)
      ? t('inventory:count.unknownLink')
      : linked.item?.isSerialized
        ? t('inventory:count.serialized', { item: linked.item.itemCode })
        : linked.location && !linked.location.isActive
          ? t('inventory:count.retiredLocation', { location: linked.location.locationCode })
          : null;
  if (refusal && !pendingBody) {
    return (
      <div className="ui-stack">
        <Message tone="info">{refusal}</Message>
        <p>
          <Link to="/inventory/count">{t('inventory:count.another')}</Link>
        </p>
      </div>
    );
  }

  const api = save.fieldErrors;
  return (
    <>
      {result && sent && <LastCount request={sent} result={result} items={items} locations={locations} />}
      <form className="ui-card ui-stack" onSubmit={submit} noValidate>
        <fieldset disabled={save.locked} className="ui-form">
          <SelectField
            label={t('inventory:fields.location')}
            value={values.locationId}
            onChange={change('locationId')}
            options={open.map((one) => ({
              value: String(one.locationId),
              label: codeAndName(one.locationCode, one.locationName),
            }))}
            placeholder={t('inventory:chooseLocation')}
            error={errors.locationId ?? api.locationId}
          />
          <SelectField
            label={t('inventory:fields.item')}
            hint={t('inventory:count.itemHint')}
            value={values.itemId}
            onChange={change('itemId')}
            options={countable.map((one) => ({
              value: String(one.itemId),
              label: one.isActive
                ? codeAndName(one.itemCode, one.itemName)
                : t('inventory:retired', { name: codeAndName(one.itemCode, one.itemName) }),
            }))}
            placeholder={t('inventory:chooseItem')}
            error={errors.itemId ?? api.itemId}
          />
          <NumberField
            label={t('inventory:count.counted')}
            hint={item ? t('inventory:inUnit', { unit: item.unitLabel }) : undefined}
            value={values.counted}
            onChange={change('counted')}
            error={errors.counted ?? api.countedQuantity}
          />
          <DateField
            label={t('inventory:count.countedOn')}
            hint={t('inventory:dayHint')}
            optional
            value={values.countedOn}
            onChange={change('countedOn')}
            error={api.countedOn}
          />
          <TextField
            label={t('inventory:count.reason')}
            hint={t('inventory:count.reasonHint')}
            value={values.reason}
            onChange={change('reason')}
            maxLength={500}
            error={errors.reason ?? api.reason}
          />
        </fieldset>
        {item && location && <Preview location={location} item={item} values={values} />}
        <SaveBar save={save}>
          <Button type="submit" variant="primary" disabled={save.locked}>
            {t('inventory:count.submit')}
          </Button>
        </SaveBar>
      </form>
    </>
  );
}

/** What the system holds on the count's day, and what the count typed so far would post. */
function Preview({ location, item, values }: { location: Location; item: Item; values: CountValues }) {
  const { t } = useTranslation();
  const format = useFormat();
  const recorded = useRecorded(location.locationId, item.itemId, values.countedOn || undefined);
  if (recorded.isPending) return <Message tone="info">{t('inventory:count.loadingRecorded')}</Message>;
  if (recorded.isError) return null; // the count still works; the API compares it anyway

  const held = format.quantity(recorded.data, item.unitLabel);
  const where = { location: location.locationCode, item: item.itemCode, quantity: held };
  const recordedText = values.countedOn
    ? t('inventory:count.recordedOn', { ...where, date: format.date(values.countedOn) })
    : t('inventory:count.recordedNow', where);
  const counted = parseDecimal(values.counted);
  const known = counted !== null && !Number.isNaN(counted) && counted >= 0;
  const difference = known ? countDifference(counted, recorded.data) : 0;
  const outcome = !known
    ? ''
    : difference > 0
      ? t('inventory:count.willSurplus', { quantity: format.quantity(difference, item.unitLabel) })
      : difference < 0
        ? t('inventory:count.willShortage', { quantity: format.quantity(-difference, item.unitLabel) })
        : t('inventory:count.willMatch');
  return <Message tone="info">{outcome ? `${recordedText} ${outcome}` : recordedText}</Message>;
}

/** The count saved last, as the API answered it, with the adjustment it posted. */
function LastCount({
  request,
  result,
  items,
  locations,
}: {
  request: CountRequest;
  result: CountResult;
  items: Item[];
  locations: Location[];
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const item = items.find((one) => one.itemId === request.itemId);
  const location = locations.find((one) => one.locationId === request.locationId);
  const unit = item?.unitLabel;
  return (
    <Section title={t('inventory:count.last')}>
      <dl className="ui-details">
        <dt>{t('inventory:fields.location')}</dt>
        <dd>{location ? codeAndName(location.locationCode, location.locationName) : request.locationId}</dd>
        <dt>{t('inventory:fields.item')}</dt>
        <dd>{item ? codeAndName(item.itemCode, item.itemName) : request.itemId}</dd>
        <dt>{t('inventory:count.countedOn')}</dt>
        <dd>{format.date(result.countedOn)}</dd>
        <dt>{t('inventory:count.recorded')}</dt>
        <dd>{format.quantity(result.recordedQuantity, unit)}</dd>
        <dt>{t('inventory:count.counted')}</dt>
        <dd>{format.quantity(result.countedQuantity, unit)}</dd>
        <dt>{t('inventory:count.difference')}</dt>
        <dd>{signedDifference(result.difference, unit, format)}</dd>
        <dt>{t('inventory:count.posted')}</dt>
        <dd>
          {result.movementId == null ? (
            t('inventory:count.nothingPosted')
          ) : (
            <Link to={`/inventory/movements/${result.movementId}`}>
              {t('inventory:count.postedAs', {
                id: result.movementId,
                type: t(`inventory:movements.types.${result.movementType}`),
              })}
            </Link>
          )}
        </dd>
      </dl>
    </Section>
  );
}
