import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate } from 'react-router';
import { saveRequest, useSave } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { Button, DateField, PageHeader, SaveBar, SelectField, TextField } from '@/shared/ui';
import { orderKeys, useCustomers, useOrders } from './queries';
import { currencies, highestNumber, orderValues, type NewOrderRequest, type OrderValues } from './values';

/** Another order has the number: the API's own code for it, and its general one, since only the number must be unique. */
const numberTaken = new Set(['sales_order_no_taken', 'already_exists']);

/** A new customer order. It starts as a draft: its lines are added on its own page, and then it's confirmed. */
export function NewOrderPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const canWrite = useCan('Write.Sales');
  const customers = useCustomers();
  const highest = highestNumber(useOrders({ page: 1, pageSize: 50 }).data?.items ?? []);
  const save = useSave<{ orderId: number }>({
    id: 'sales.order.new',
    refresh: [orderKeys.lists()],
    onSaved: (created) => void navigate(`../${created.orderId}`, { replace: true }),
  });
  const [values, setValues] = useState(() => orderValues(save.pending?.body as NewOrderRequest | undefined));
  const [errors, setErrors] = useState<Partial<Record<keyof OrderValues, string>>>({});

  if (!canWrite) return <Navigate to=".." replace />;

  const change = (field: keyof OrderValues) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  function submit(event: FormEvent) {
    event.preventDefault();
    const required = t('shared:fields.required');
    const found: typeof errors = {};
    if (!values.orderNo.trim()) found.orderNo = required;
    if (!values.customerId) found.customerId = required;
    if (!values.orderedOn) found.orderedOn = required;
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    void save.save(
      saveRequest('post', '/api/sales-orders', {
        body: {
          orderNo: values.orderNo.trim(),
          customerId: Number(values.customerId),
          orderedOn: values.orderedOn,
          currencyCode: values.currencyCode,
        },
      }),
    );
  }

  const api = save.fieldErrors;
  const taken = numberTaken.has(save.problem?.code ?? '') ? t('sales:orders.numberTaken') : undefined;
  return (
    <div className="ui-stack">
      <PageHeader title={t('sales:orders.newTitle')} description={t('sales:orders.newDescription')} back=".." />
      <form className="ui-card ui-stack" onSubmit={submit} noValidate>
        <fieldset disabled={save.locked} className="ui-form">
          <TextField
            label={t('sales:orders.fields.number')}
            value={values.orderNo}
            onChange={change('orderNo')}
            maxLength={24}
            hint={highest && t('sales:orders.numberHint', { highest })}
            error={errors.orderNo ?? api.orderNo ?? taken}
          />
          <SelectField
            label={t('sales:orders.fields.customer')}
            value={values.customerId}
            onChange={change('customerId')}
            placeholder={t('sales:orders.chooseCustomer')}
            options={(customers.data?.items ?? [])
              .filter((customer) => customer.isActive || String(customer.customerId) === values.customerId)
              .map((customer) => ({
                value: String(customer.customerId),
                label: `${customer.customerCode} – ${customer.customerName}`,
              }))}
            error={errors.customerId ?? api.customerId}
          />
          <DateField
            label={t('sales:orders.fields.orderedOn')}
            value={values.orderedOn}
            onChange={change('orderedOn')}
            hint={t('sales:orders.orderedOnHint')}
            error={errors.orderedOn ?? api.orderedOn}
          />
          <SelectField
            label={t('sales:orders.fields.currency')}
            value={values.currencyCode}
            onChange={change('currencyCode')}
            options={currencies.map((code) => ({ value: code, label: code }))}
            error={api.currencyCode}
          />
        </fieldset>
        <SaveBar save={save}>
          <Button type="submit" variant="primary" disabled={save.locked}>
            {t('sales:orders.create')}
          </Button>
        </SaveBar>
      </form>
    </div>
  );
}
