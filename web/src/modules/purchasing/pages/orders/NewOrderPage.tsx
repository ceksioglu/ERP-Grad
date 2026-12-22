import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat } from '@/shared/format';
import { Button, DateField, PageHeader, SaveBar, SelectField, TextField } from '@/shared/ui';
import { emptyLine, readLines, type LineErrors, type LineValues } from '../../common/lines';
import { LinesEditor } from '../../common/LinesEditor';
import { purchasingKeys, useSuppliers, type OrderRequest } from '../../common/queries';

/** A new draft order to one supplier. Without a price, a line takes the supplier's list price. */
export function NewOrderPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const format = useFormat();
  const canWrite = useCan('Write.Purchasing');
  const suppliers = useSuppliers();
  const save = useSave({
    id: 'purchasing.order.new',
    refresh: [purchasingKeys.all],
    onSaved: (created: { orderId: number }) => void navigate(`../${created.orderId}`, { replace: true }),
  });
  const pending = save.pending?.body as OrderRequest | undefined;
  const [supplierId, setSupplierId] = useState(pending?.supplierId ? String(pending.supplierId) : '');
  const [expectedOn, setExpectedOn] = useState(pending?.expectedOn ?? '');
  const [notes, setNotes] = useState(pending?.notes ?? '');
  const [lines, setLines] = useState<LineValues[]>(
    pending?.lines?.map((line) => ({
      itemId: String(line.itemId ?? ''),
      quantity: format.numberInput(line.quantity),
      price: format.numberInput(line.unitPrice),
    })) ?? [emptyLine],
  );
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [lineErrors, setLineErrors] = useState<LineErrors[]>([]);

  if (!canWrite) return <Navigate to=".." replace />;

  function submit(event: FormEvent) {
    event.preventDefault();
    const found: Record<string, string> = {};
    if (!supplierId) found.supplierId = t('shared:fields.required');
    if (!expectedOn) found.expectedOn = t('shared:fields.required');
    const read = readLines(lines, { required: t('shared:fields.required'), number: t('shared:fields.number') });
    setErrors(found);
    setLineErrors(read.errors);
    if (Object.keys(found).length > 0 || !read.lines) return;
    void save.save(
      saveRequest('post', '/api/purchase-orders', {
        body: {
          supplierId: Number(supplierId),
          expectedOn,
          notes: notes.trim() || null,
          lines: read.lines.map((line) => ({ itemId: line.itemId, quantity: line.quantity, unitPrice: line.price })),
        },
      }),
    );
  }

  const api = save.fieldErrors;
  return (
    <div className="ui-stack">
      <PageHeader title={t('purchasing:orders.newTitle')} back=".." />
      <form className="ui-card ui-stack" onSubmit={submit} noValidate>
        <fieldset disabled={save.locked} className="ui-form">
          <SelectField
            label={t('purchasing:fields.supplier')}
            value={supplierId}
            onChange={(event) => setSupplierId(event.target.value)}
            placeholder={t('purchasing:fields.chooseSupplier')}
            options={(suppliers.data?.items ?? [])
              .filter((supplier) => supplier.isActive)
              .map((supplier) => ({ value: String(supplier.supplierId), label: supplier.supplierName }))}
            error={errors.supplierId ?? api.supplierId}
          />
          <DateField
            label={t('purchasing:orders.fields.expectedOn')}
            value={expectedOn}
            onChange={(event) => setExpectedOn(event.target.value)}
            error={errors.expectedOn ?? api.expectedOn}
          />
          <TextField
            label={t('purchasing:fields.notes')}
            value={notes}
            onChange={(event) => setNotes(event.target.value)}
            optional
            maxLength={2000}
            error={api.notes}
          />
        </fieldset>
        <fieldset disabled={save.locked}>
          <legend>{t('purchasing:lines.title')}</legend>
          <LinesEditor
            lines={lines}
            errors={lineErrors}
            priceLabel={t('purchasing:orders.fields.unitPrice')}
            onChange={setLines}
          />
        </fieldset>
        <SaveBar save={save}>
          <Button type="submit" variant="primary" disabled={save.locked}>
            {t('purchasing:orders.create')}
          </Button>
        </SaveBar>
      </form>
    </div>
  );
}
