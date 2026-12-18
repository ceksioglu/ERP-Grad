import type { components } from '@/shared/api/generated/schema';
import type { Formatters } from '@/shared/format';

export type WorkCenter = components['schemas']['WorkCenterDetails'];
export type WorkCenterRequest = components['schemas']['WorkCenterRequest'];

/** The form's values: strings, as typed. */
export interface Values {
  code: string;
  name: string;
  departmentId: string;
  capacity: string;
  hourlyRate: string;
}

/** The form's values from a saved work centre, or from the request a pending save is waiting to send again. */
export function formValues(source: Partial<WorkCenterRequest> | undefined, format: Formatters): Values {
  return {
    code: source?.workCenterCode ?? '',
    name: source?.workCenterName ?? '',
    departmentId: source?.departmentId ? String(source.departmentId) : '',
    capacity: format.numberInput(source?.capacityHoursPerDay),
    hourlyRate: format.numberInput(source?.hourlyRate),
  };
}
