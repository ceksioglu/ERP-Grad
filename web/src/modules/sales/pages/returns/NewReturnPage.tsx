import { useQueries, useQueryClient } from '@tanstack/react-query';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate, useParams } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { parseDecimal, useFormat } from '@/shared/format';
import {
  Button,
  CheckboxGroup,
  DateField,
  Dialog,
  Message,
  NumberField,
  PageHeader,
  QueryView,
  SaveBar,
  SelectField,
  TextField,
} from '@/shared/ui';
import { useInvoice } from '../invoices/queries';
import { apiToday, type Invoice } from '../invoices/values';
import { orderKeys, useItems, useOrder } from '../orders/queries';
import { itemLabel, type Order } from '../orders/values';
import { stockKey, useLocations } from '../shipments/queries';
import { unitsWithCustomer, useCreditNotes } from './queries';
import { returnable, type ReturnRequest } from './values';

type InvoiceLine = Invoice['lines'][number];

type CreditNotes = NonNullable<ReturnType<typeof useCreditNotes>['data']>;
type CreditEvidence = number[] | null; // null is unknown, not an empty history

/** IDs are enough: notes are immutable, and a reversal is a new linked note. */
function activeFinancialCreditIds(notes: CreditNotes) {
  const reversed = new Set(notes.map((row) => row.reversesCreditNoteId));
  return notes
    .filter((row) => row.reversesCreditNoteId == null && row.returns.length === 0 && !reversed.has(row.creditNoteId))
    .map((row) => row.creditNoteId)
    .sort((a, b) => a - b);
}

/** Returned goods go back in stock and are credited only up to the remaining billed net and tax. */
export function NewReturnPage() {
  const { t } = useTranslation();
  const params = useParams();
  const orderId = Number(params.id);
  const canWrite = useCan('Write.Sales');
  const order = useOrder(orderId);
  const invoice = useInvoice(orderId, Number(params.invoiceId));
  if (!canWrite) return <Navigate to=".." replace />;
  return (
    <QueryView query={order}>
      {(sold) => (
        <QueryView query={invoice}>
          {(details) => (
            <div className="ui-stack">
              <PageHeader
                title={t('sales:returns.title', { number: details.invoiceNo })}
                description={t('sales:returns.description')}
                back=".."
              />
              <ReturnForm
                order={sold}
                invoice={details}
                reloading={order.fetchStatus !== 'idle' || invoice.fetchStatus !== 'idle'}
              />
            </div>
          )}
        </QueryView>
      )}
    </QueryView>
  );
}

interface Errors {
  creditNoteNo?: string;
  returnedOn?: string;
  reason?: string;
  locationId?: string;
  /** Nothing was chosen at all. */
  lines?: string;
  /** Per order line. */
  line: Record<number, string>;
}

/** `reloading`: the invoice is being read again. What can come back depends on it, so nothing is sent meanwhile. */
function ReturnForm({ order, invoice, reloading }: { order: Order; invoice: Invoice; reloading: boolean }) {
  const { t } = useTranslation();
  const format = useFormat();
  const navigate = useNavigate();
  const client = useQueryClient();
  const items = useItems().data?.items;
  const locations = useLocations();
  const creditNotes = useCreditNotes(order.orderId, invoice.invoiceId);
  const save = useSave({
    id: `sales.invoice.${invoice.invoiceId}.return`,
    refresh: [orderKeys.one(order.orderId), stockKey],
    onSaved: () => void navigate('..', { replace: true }),
  });
  const pending = save.pending?.body as ReturnRequest | undefined;
  const pendingLine = (line: InvoiceLine) => pending?.lines.find((one) => one.orderLineId === line.orderLineId);
  const today = apiToday(order) ?? '';

  const [creditNoteNo, setCreditNoteNo] = useState(pending?.creditNoteNo ?? '');
  const [returnedOn, setReturnedOn] = useState(pending?.returnedOn ?? today);
  const [reason, setReason] = useState(pending?.reason ?? '');
  const [locationId, setLocationId] = useState(pending ? String(pending.lines[0]!.locationId) : '');
  // Nothing comes back until it's typed or ticked. A pending save shows what is on its way.
  const [typed, setTyped] = useState<Record<number, string>>(() =>
    Object.fromEntries(
      pending?.lines
        .filter((line) => !line.serialNumbers)
        .map((l) => [l.orderLineId, format.numberInput(l.quantity)]) ?? [],
    ),
  );
  const [ticked, setTicked] = useState<Record<number, string[]>>(() =>
    Object.fromEntries(pending?.lines.map((line) => [line.orderLineId, line.serialNumbers ?? []]) ?? []),
  );
  const [errors, setErrors] = useState<Errors>({ line: {} });
  // The return the open question is about. Only that one is sent.
  const [asking, setAsking] = useState<{ request: ReturnRequest; credits: CreditEvidence; unknown: boolean }>();
  const [changed, setChanged] = useState(false);
  const [creditChanged, setCreditChanged] = useState(false);
  const [checkingCredit, setCheckingCredit] = useState(false);
  const review = useRef({ active: false, waiting: false, revision: 0 });
  useEffect(() => {
    const current = review.current;
    current.active = true;
    return () => {
      current.active = false;
      current.revision++;
    };
  }, []);
  useEffect(() => {
    review.current.revision++;
  }, [order, invoice, reloading]);

  // A pending save's own lines stay listed: if it was saved, they may have nothing left to come back.
  const lines = invoice.lines.filter((line) => returnable(line) > 0 || pendingLine(line));
  const isSerialized = (line: InvoiceLine) =>
    order.lines.find((one) => one.orderLineId === line.orderLineId)?.progress?.isSerialized ?? false;
  const serialized = lines.filter(isSerialized);
  const unitQueries = useQueries({ queries: serialized.map((line) => unitsWithCustomer(line.orderLineId)) });
  const unitsOf = (line: InvoiceLine) => unitQueries[serialized.indexOf(line)]!;
  // The units on offer are being read again, or couldn't be: nothing is sent until they are the ones out there now.
  const blocked = reloading || unitQueries.some((query) => query.fetchStatus !== 'idle' || !query.isSuccess);

  const itemOf = (line: InvoiceLine) => items?.find((one) => one.itemId === line.itemId);
  const labelOf = (line: InvoiceLine) => {
    const item = itemOf(line);
    return t('sales:invoices.lineQuantity', { no: line.lineNo, item: item ? itemLabel(item) : `#${line.itemId}` });
  };
  const leftOf = (line: InvoiceLine) => format.quantity(returnable(line), itemOf(line)?.unitLabel);
  const clear = (field: 'creditNoteNo' | 'returnedOn' | 'reason' | 'locationId') =>
    setErrors((previous) => ({ ...previous, [field]: undefined }));
  const clearLine = (line: InvoiceLine) =>
    setErrors(({ line: { [line.orderLineId]: _, ...others }, lines: __, ...rest }) => ({ ...rest, line: others }));

  // Someone else may have recorded a return meanwhile.
  const refused = save.status === 'refused';
  useEffect(() => {
    if (!refused) return;
    void client.invalidateQueries({ queryKey: orderKeys.one(order.orderId) });
    void client.invalidateQueries({ queryKey: stockKey });
  }, [refused, client, order.orderId]);

  /** The request, checked against the invoice as it is now; or nothing, with the reasons at their fields. */
  function check(): ReturnRequest | undefined {
    const found: Errors = { line: {} };
    const required = t('shared:fields.required');
    if (!creditNoteNo.trim()) found.creditNoteNo = required;
    if (!reason.trim()) found.reason = required;
    if (!locationId) found.locationId = required;
    if (!returnedOn) found.returnedOn = required;
    else if (today && returnedOn > today) found.returnedOn = t('sales:returns.future');
    else if (returnedOn < invoice.issuedOn)
      found.returnedOn = t('sales:returns.beforeInvoice', { date: format.date(invoice.issuedOn) });
    const request: ReturnRequest['lines'] = [];
    for (const line of lines) {
      const { orderLineId } = line;
      const over = t('sales:returns.overLeft', { quantity: leftOf(line) });
      const to = { orderLineId, locationId: Number(locationId) };
      if (isSerialized(line)) {
        const serialNumbers = ticked[orderLineId] ?? [];
        const out = new Set(unitsOf(line).data?.map((unit) => unit.serialNumber));
        const gone = serialNumbers.filter((serial) => !out.has(serial));
        if (gone.length > 0) found.line[orderLineId] = t('sales:returns.serialsGone', { serials: gone.join(', ') });
        else if (serialNumbers.length > returnable(line)) found.line[orderLineId] = over;
        else if (serialNumbers.length > 0) request.push({ ...to, quantity: serialNumbers.length, serialNumbers });
        continue;
      }
      const quantity = parseDecimal(typed[orderLineId] ?? '');
      if (quantity === null || quantity === 0) continue; // stays with the customer
      if (Number.isNaN(quantity)) found.line[orderLineId] = t('shared:fields.number');
      else if (quantity < 0 || quantity > returnable(line)) found.line[orderLineId] = over;
      else request.push({ ...to, quantity });
    }
    const wrongLines = Object.keys(found.line).length > 0;
    if (request.length === 0 && !wrongLines) found.lines = t('sales:returns.noLines');
    setErrors(found);
    if (wrongLines || Object.keys(found).length > 1) return undefined; // more than "line": another field is wrong
    return { creditNoteNo: creditNoteNo.trim(), returnedOn, reason: reason.trim(), lines: request };
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    if (save.locked || blocked || review.current.waiting) return;
    setChanged(false);
    setCreditChanged(false);
    const request = check();
    const credits =
      creditNotes.isSuccess && creditNotes.fetchStatus === 'idle' && creditNotes.data
        ? activeFinancialCreditIds(creditNotes.data)
        : null;
    if (request) setAsking({ request, credits, unknown: credits === null });
  }

  /** The customer must see the notice for the credit history actually checked before this write. */
  async function send() {
    const current = review.current;
    if (!asking || current.waiting || blocked) return;
    const body = check();
    if (!body || JSON.stringify(body) !== JSON.stringify(asking.request)) {
      setAsking(undefined);
      if (body) setChanged(true);
      return;
    }

    current.waiting = true;
    const revision = current.revision;
    setCheckingCredit(true);
    let timeout: ReturnType<typeof setTimeout> | undefined;
    try {
      // This extra read is advisory. A failed or slow history must not disable a valid physical return.
      const evidence = await Promise.race([
        creditNotes.refetch({ cancelRefetch: false }).then(
          (fresh) => (fresh.isSuccess && fresh.data ? activeFinancialCreditIds(fresh.data) : null),
          () => null,
        ),
        new Promise<null>((resolve) => {
          timeout = setTimeout(() => resolve(null), 2000);
        }),
      ]);
      if (!current.active) return;
      if (current.revision !== revision) {
        setAsking(undefined);
        setChanged(true);
        return;
      }
      // Keep the warnings already shown for this exact return. A slow check does not erase a known
      // list, and a completed empty read does not invalidate an acknowledged unknown-history warning.
      if (evidence === null && !asking.unknown) {
        setAsking({ ...asking, unknown: true });
        return;
      }
      if (
        evidence !== null &&
        JSON.stringify(evidence) !== JSON.stringify(asking.credits) &&
        (evidence.length > 0 || (!asking.unknown && asking.credits !== null))
      ) {
        setCreditChanged(asking.credits !== null);
        setAsking({ ...asking, credits: evidence });
        return;
      }
      setAsking(undefined);
      const params = { path: { orderId: order.orderId, invoiceId: invoice.invoiceId } };
      void save.save(saveRequest('post', '/api/sales-orders/{orderId}/invoices/{invoiceId}/returns', { params, body }));
    } finally {
      clearTimeout(timeout);
      current.waiting = false;
      if (current.active) setCheckingCredit(false);
    }
  }

  if (invoice.status !== 'ISSUED' || (lines.length === 0 && save.status === 'idle'))
    return <p className="ui-card ui-state">{t('sales:returns.nothing')}</p>;

  const api = save.fieldErrors;
  const taken = save.problem?.code === 'sales_credit_no_taken' ? t('sales:returns.numberTaken') : undefined;
  return (
    <form className="ui-card ui-stack" onSubmit={submit} noValidate>
      <fieldset disabled={save.locked || checkingCredit} className="ui-form">
        <TextField
          label={t('sales:returns.number')}
          value={creditNoteNo}
          onChange={(event) => {
            setCreditNoteNo(event.target.value);
            clear('creditNoteNo');
          }}
          maxLength={24}
          hint={t('sales:returns.numberHint')}
          error={errors.creditNoteNo ?? api.creditNoteNo ?? taken}
        />
        <DateField
          label={t('sales:returns.returnedOn')}
          value={returnedOn}
          min={invoice.issuedOn}
          max={today || undefined}
          onChange={(event) => {
            setReturnedOn(event.target.value);
            clear('returnedOn');
          }}
          error={errors.returnedOn ?? api.returnedOn}
        />
        <SelectField
          label={t('sales:returns.to')}
          value={locationId}
          onChange={(event) => {
            setLocationId(event.target.value);
            clear('locationId');
          }}
          placeholder={t('sales:returns.choose')}
          options={(locations.data ?? [])
            .filter((location) => location.isActive || String(location.locationId) === locationId)
            .map((location) => ({
              value: String(location.locationId),
              label: `${location.locationCode} – ${location.locationName}`,
            }))}
          error={errors.locationId}
        />
        <TextField
          label={t('sales:returns.reason')}
          value={reason}
          onChange={(event) => {
            setReason(event.target.value);
            clear('reason');
          }}
          maxLength={500}
          error={errors.reason ?? api.reason}
        />
        {lines.map((line) => {
          const chosen = ticked[line.orderLineId] ?? [];
          if (!isSerialized(line))
            return (
              <NumberField
                key={line.orderLineId}
                label={labelOf(line)}
                hint={t('sales:returns.left', { quantity: leftOf(line) })}
                value={typed[line.orderLineId] ?? ''}
                onChange={(event) => {
                  setTyped((previous) => ({ ...previous, [line.orderLineId]: event.target.value }));
                  clearLine(line);
                }}
                error={errors.line[line.orderLineId]}
              />
            );
          return (
            <QueryView key={line.orderLineId} query={unitsOf(line)}>
              {(out) => {
                // A ticked unit that came back meanwhile stays listed, so it can be seen and unticked. While a save
                // waits for its answer, that save may be what brought it back.
                const gone = chosen.filter((serial) => !out.some((unit) => unit.serialNumber === serial));
                return (
                  <CheckboxGroup
                    label={labelOf(line)}
                    hint={t('sales:returns.serialsLeft', { quantity: leftOf(line) })}
                    empty={t('sales:returns.serialsEmpty')}
                    options={[
                      ...gone.map((serial) => ({
                        value: serial,
                        label: save.locked ? serial : t('sales:returns.serialGone', { serial }),
                      })),
                      ...out.map((unit) => ({ value: unit.serialNumber, label: unit.serialNumber })),
                    ]}
                    values={chosen}
                    onChange={(next) => {
                      setTicked((previous) => ({ ...previous, [line.orderLineId]: next }));
                      clearLine(line);
                    }}
                    error={errors.line[line.orderLineId]}
                  />
                );
              }}
            </QueryView>
          );
        })}
      </fieldset>
      {(errors.lines ?? api.lines) && (
        <p className="ui-field__error" role="alert">
          {errors.lines ?? api.lines}
        </p>
      )}
      {changed && <Message tone="warning">{t('sales:returns.changed')}</Message>}
      <SaveBar save={save}>
        <Button type="submit" variant="primary" disabled={save.locked || blocked || checkingCredit}>
          {t('sales:returns.record')}
        </Button>
      </SaveBar>
      {asking && (
        <Dialog
          title={t('sales:returns.confirmTitle', { number: asking.request.creditNoteNo })}
          onClose={() => !review.current.waiting && setAsking(undefined)}
          actions={
            <>
              <Button disabled={checkingCredit} onClick={() => setAsking(undefined)}>
                {t('shared:actions.cancel')}
              </Button>
              <Button variant="primary" disabled={blocked || checkingCredit} onClick={() => void send()}>
                {t('sales:returns.record')}
              </Button>
            </>
          }
        >
          <p>{t('sales:returns.confirmMessage')}</p>
          {creditChanged && <Message tone="warning">{t('sales:returns.creditHistoryChanged')}</Message>}
          {asking.unknown && <Message tone="warning">{t('sales:returns.creditHistoryUnavailable')}</Message>}
          {!!asking.credits?.length && <Message tone="warning">{t('sales:returns.creditCapWarning')}</Message>}
        </Dialog>
      )}
    </form>
  );
}
