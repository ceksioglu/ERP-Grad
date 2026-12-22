import type { components } from '@/shared/api/generated/schema';
import type { Formatters } from '@/shared/format';
import type { BadgeTone } from '@/shared/ui';

export type PlanSummary = components['schemas']['PlanSummary'];
export type Plan = components['schemas']['PlanDetails'];
export type PlanLine = components['schemas']['PlanLineDetails'];
export type PlanRequest = components['schemas']['PlanRequest'];
export type PlanLineRequest = components['schemas']['PlanLineRequest'];
export type PlanRequirements = components['schemas']['PlanRequirements'];
export type OrderLineToPlan = components['schemas']['OrderLineToPlan'];

export const planStatuses = ['DRAFT', 'APPROVED', 'CLOSED'] as const;
export type PlanStatus = (typeof planStatuses)[number];

/** Drafts are still being worked on; approved plans take production orders; closed ones are done. */
export function statusTone(status: string): BadgeTone {
  return status === 'APPROVED' ? 'success' : status === 'DRAFT' ? 'info' : 'neutral';
}

/** The plan form's values: strings, as typed. */
export interface PlanValues {
  name: string;
  periodStart: string;
  periodEnd: string;
}

/** From a saved plan, or from the request a pending save is waiting to send again. */
export function planValues(source: Partial<PlanRequest> | undefined): PlanValues {
  return {
    name: source?.planName ?? '',
    periodStart: source?.periodStart ?? '',
    periodEnd: source?.periodEnd ?? '',
  };
}

/** The line form's values. An empty order line means the line is for stock. */
export interface LineValues {
  itemId: string;
  orderLineId: string;
  quantity: string;
  start: string;
  finish: string;
}

/** From a saved line, from a pending save's request, or a new line's: the plan's period by default. */
export function lineValues(source: Partial<PlanLineRequest> | undefined, plan: Plan, format: Formatters): LineValues {
  return {
    itemId: source?.itemId ? String(source.itemId) : '',
    orderLineId: source?.salesOrderLineId ? String(source.salesOrderLineId) : '',
    quantity: format.numberInput(source?.plannedQuantity),
    start: source?.plannedStartDate ?? plan.periodStart,
    finish: source?.plannedFinishDate ?? plan.periodEnd,
  };
}

/** A saved line as the request that would save it again. */
export function lineRequest(line: PlanLine): PlanLineRequest {
  return {
    itemId: line.itemId,
    salesOrderLineId: line.salesOrderLineId,
    plannedQuantity: line.plannedQuantity,
    plannedStartDate: line.plannedStartDate,
    plannedFinishDate: line.plannedFinishDate,
  };
}
