import { useState, type FormEvent, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Navigate, useNavigate, useSearchParams } from 'react-router';
import { saveRequest, useSave, type Save } from '@/shared/api/saves';
import { useCan } from '@/shared/api/session';
import { useFormat, type Formatters } from '@/shared/format';
import {
  Button,
  DateField,
  NumberField,
  PageHeader,
  QueryView,
  SaveBar,
  SelectField,
  type SelectOption,
} from '@/shared/ui';
import { planKeys } from '../plans/queries';
import type { PlanLine } from '../plans/values';
import { orderKeys, useActiveEmployees, useApprovedPlans, useChosenPlan } from './queries';
import { employeeLabel, newOrderValues, quantityOf, type NewOrderRequest, type NewOrderValues } from './values';

/**
 * A new production order for part of an approved plan line (MFG-9 to MFG-12). A plan line's "New order" opens this with
 * the plan and the line chosen. The order's BOM, routing, components and operations come from the API.
 */
export function NewOrderPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [search] = useSearchParams();
  const canWrite = useCan('Write.Manufacturing');
  const format = useFormat();
  const save = useSave<{ productionOrderId: number }>({
    id: 'manufacturing.order.new',
    refresh: [orderKeys.all, planKeys.all], // the line's other orders show what they all require together
    onSaved: (created) => void navigate(`../${created.productionOrderId}`, { replace: true }),
  });
  // A pending save from an earlier visit. Decided once: this visit's own save must not swap the form for a new one, which
  // would lose what was typed when the API refuses it.
  const [resumed] = useState(() => save.pending?.body as NewOrderRequest | undefined);

  if (!canWrite) return <Navigate to=".." replace />;
  const header = (
    <PageHeader
      title={t('manufacturing:orders.newTitle')}
      description={t('manufacturing:orders.newDescription')}
      back=".."
    />
  );
  const form = (initial: NewOrderValues) => (
    <NewOrderForm
      initial={initial}
      save={save}
      onSubmit={(body) => void save.save(saveRequest('post', '/api/production-orders', { params: {}, body }))}
    />
  );
  // A pending save comes back with its own request; its plan isn't in it, so the plan list starts empty.
  if (resumed) {
    return (
      <div className="ui-stack">
        {header}
        {form(newOrderValues(resumed, '', format))}
      </div>
    );
  }
  return (
    <div className="ui-stack">
      {header}
      <FromAddress planId={search.get('planId') ?? ''} lineId={search.get('lineId') ?? ''}>
        {form}
      </FromAddress>
    </div>
  );
}

/** From a plan line's "New order": waits for the plan, then opens the form with the line and what's left of it. */
function FromAddress({
  planId,
  lineId,
  children,
}: {
  planId: string;
  lineId: string;
  children: (initial: NewOrderValues) => ReactNode;
}) {
  const format = useFormat();
  const id = Number(planId) > 0 && lineId ? Number(planId) : 0;
  const plan = useChosenPlan(id);
  const blank = newOrderValues(undefined, Number(planId) > 0 ? planId : '', format);
  if (!id) return <>{children(blank)}</>;
  return (
    <QueryView query={plan}>
      {(details) => {
        const line = details.lines.find((candidate) => String(candidate.planLineId) === lineId);
        return <>{children(line ? fill(blank, line, format) : blank)}</>;
      }}
    </QueryView>
  );
}

const leftOf = (line: PlanLine) => line.plannedQuantity - line.assignedQuantity;

/** The line chosen, with what's left of it and its dates. */
function fill(previous: NewOrderValues, line: PlanLine, format: Formatters): NewOrderValues {
  return {
    ...previous,
    planLineId: String(line.planLineId),
    quantity: format.numberInput(leftOf(line)),
    start: line.plannedStartDate,
    finish: line.plannedFinishDate,
  };
}

function NewOrderForm({
  initial,
  save,
  onSubmit,
}: {
  initial: NewOrderValues;
  save: Save<{ productionOrderId: number }>;
  onSubmit: (request: NewOrderRequest) => void;
}) {
  const { t } = useTranslation();
  const format = useFormat();
  const [values, setValues] = useState(initial);
  const [errors, setErrors] = useState<Partial<Record<keyof NewOrderValues, string>>>({});
  const plans = useApprovedPlans();
  const planId = Number(values.planId) > 0 ? Number(values.planId) : 0;
  const plan = useChosenPlan(planId);
  const employees = useActiveEmployees();
  const lines = planId && plan.data?.planId === planId ? plan.data.lines : [];

  const planOptions: SelectOption[] = (plans.data?.items ?? []).map((one) => ({
    value: String(one.planId),
    label: `${one.planNo} · ${one.planName}`,
  }));
  if (planId && plan.data && !planOptions.some((option) => option.value === String(planId))) {
    planOptions.unshift({ value: String(planId), label: `${plan.data.planNo} · ${plan.data.planName}` });
  }
  const lineOptions: SelectOption[] = lines
    .filter((line) => leftOf(line) > 0 || String(line.planLineId) === values.planLineId)
    .map((line) => ({
      value: String(line.planLineId),
      label: t('manufacturing:orders.lineOption', {
        no: line.lineNo,
        item: `${line.itemCode} – ${line.itemName}`,
        left: format.quantity(leftOf(line), line.unitLabel),
      }),
    }));
  const chosen = lines.find((line) => String(line.planLineId) === values.planLineId);
  const employeeOptions: SelectOption[] = (employees.data?.items ?? []).map((employee) => ({
    value: String(employee.employeeId),
    label: employeeLabel(employee),
  }));

  const change = (field: keyof NewOrderValues) => (event: { target: { value: string } }) =>
    setValues((previous) => ({ ...previous, [field]: event.target.value }));

  function choosePlan(value: string) {
    setValues((previous) => ({ ...previous, planId: value, planLineId: '', quantity: '', start: '', finish: '' }));
  }

  function chooseLine(value: string) {
    const line = lines.find((candidate) => String(candidate.planLineId) === value);
    setValues((previous) => (line ? fill(previous, line, format) : { ...previous, planLineId: value }));
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    const quantity = quantityOf(values.quantity);
    const found: Partial<Record<keyof NewOrderValues, string>> = {};
    if (!values.planLineId) found.planLineId = t('shared:fields.required');
    if (quantity === null) found.quantity = t('shared:fields.required');
    else if (Number.isNaN(quantity)) found.quantity = t('shared:fields.number');
    if (!values.start) found.start = t('shared:fields.required');
    if (!values.finish) found.finish = t('shared:fields.required');
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    onSubmit({
      productionPlanLineId: Number(values.planLineId),
      plannedQuantity: quantity!,
      plannedStartDate: values.start,
      plannedFinishDate: values.finish,
      responsibleEmployeeId: values.responsibleId ? Number(values.responsibleId) : null,
    });
  }

  const api = save.fieldErrors;
  return (
    <form className="ui-card ui-stack" onSubmit={submit} noValidate>
      <fieldset disabled={save.locked} className="ui-form">
        <SelectField
          label={t('manufacturing:orders.fields.plan')}
          value={values.planId}
          onChange={(event) => choosePlan(event.target.value)}
          options={planOptions}
          placeholder={t('manufacturing:orders.choosePlan')}
          hint={t('manufacturing:orders.planHint')}
        />
        <SelectField
          label={t('manufacturing:orders.fields.planLine')}
          value={values.planLineId}
          onChange={(event) => chooseLine(event.target.value)}
          options={lineOptions}
          placeholder={t('manufacturing:orders.chooseLine')}
          disabled={!planId}
          hint={
            chosen
              ? t('manufacturing:orders.lineHint', {
                  planned: format.quantity(chosen.plannedQuantity, chosen.unitLabel),
                  left: format.quantity(leftOf(chosen), chosen.unitLabel),
                  for: chosen.salesOrderNo ?? t('manufacturing:plans.lines.forStock'),
                })
              : undefined
          }
          error={errors.planLineId ?? api.productionPlanLineId}
        />
        <NumberField
          label={t('manufacturing:orders.fields.quantity')}
          hint={chosen && t('manufacturing:plans.lines.quantityHint', { unit: chosen.unitLabel })}
          value={values.quantity}
          onChange={change('quantity')}
          error={errors.quantity ?? api.plannedQuantity}
        />
        <DateField
          label={t('manufacturing:orders.fields.plannedStart')}
          value={values.start}
          onChange={change('start')}
          error={errors.start ?? api.plannedStartDate}
        />
        <DateField
          label={t('manufacturing:orders.fields.plannedFinish')}
          value={values.finish}
          onChange={change('finish')}
          error={errors.finish ?? api.plannedFinishDate}
        />
        <SelectField
          label={t('manufacturing:orders.fields.responsible')}
          value={values.responsibleId}
          onChange={change('responsibleId')}
          options={employeeOptions}
          placeholder={t('manufacturing:orders.responsibleMe')}
          optional
          error={api.responsibleEmployeeId}
        />
      </fieldset>
      <SaveBar save={save}>
        <Button type="submit" variant="primary" disabled={save.locked}>
          {t('manufacturing:orders.create')}
        </Button>
      </SaveBar>
    </form>
  );
}
