import type { components } from '@/shared/api/generated/schema';

export type Location = components['schemas']['LocationDetails'];
export type LocationRequest = components['schemas']['LocationRequest'];

export const locationTypes = ['WAREHOUSE', 'STORE'] as const;

/** The form's values: text as typed. */
export interface Values {
  code: string;
  name: string;
  type: string;
}

/** The form's values from a saved location, or from the request a pending save is waiting to send again. */
export function formValues(source: Partial<LocationRequest> | undefined): Values {
  return {
    code: source?.locationCode ?? '',
    name: source?.locationName ?? '',
    type: source?.locationType ?? '',
  };
}
