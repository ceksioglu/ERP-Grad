import type { components } from '@/shared/api/generated/schema';

export type RoutingSummary = components['schemas']['RoutingSummary'];
export type Routing = components['schemas']['RoutingDetails'];
export type Operation = components['schemas']['OperationDetails'];
export type OperationRequest = components['schemas']['OperationRequest'];

/**
 * The routing's minutes added up: setup once per production order, and run time for each unit made. Minutes, not
 * amounts of money, so the browser may add them up (docs/frontend-guide.md, section 6).
 */
export function routingTotals(operations: readonly Operation[]): { setup: number; run: number } {
  return operations.reduce(
    (total, operation) => ({
      setup: total.setup + operation.setupMinutes,
      run: total.run + operation.runMinutesPerUnit,
    }),
    { setup: 0, run: 0 },
  );
}

/** The step form's values: strings, as typed. An empty number takes the next ten; an empty setup is none. */
export interface OperationValues {
  operationNo: string;
  name: string;
  workCenterId: string;
  setupMinutes: string;
  runMinutes: string;
}

/** From a saved step, from a pending save's request, or a new step's: all empty. */
export function operationValues(
  source: Partial<OperationRequest> | undefined,
  input: (value: number | null | undefined) => string,
): OperationValues {
  return {
    operationNo: source?.operationNo != null ? String(source.operationNo) : '',
    name: source?.operationName ?? '',
    workCenterId: source?.workCenterId ? String(source.workCenterId) : '',
    setupMinutes: source?.setupMinutes ? input(source.setupMinutes) : '',
    runMinutes: input(source?.runMinutesPerUnit),
  };
}

/** A saved step as the request that would save it again. */
export function operationRequest(operation: Operation): OperationRequest {
  return {
    operationNo: operation.operationNo,
    operationName: operation.operationName,
    workCenterId: operation.workCenterId,
    setupMinutes: operation.setupMinutes,
    runMinutesPerUnit: operation.runMinutesPerUnit,
  };
}
