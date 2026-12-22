import type { components } from '@/shared/api/generated/schema';

export type Customer = components['schemas']['CustomerDetails'];
export type CustomerRequest = components['schemas']['CustomerRequest'];

export const customerTypes = ['CORPORATE', 'INDIVIDUAL'] as const;

/** The form's values: text as typed. */
export interface Values {
  name: string;
  type: string;
  taxOffice: string;
  taxNumber: string;
  contactPerson: string;
  email: string;
  phone: string;
  address: string;
  city: string;
}

/** The form's values from a saved customer, or from the request a pending save is waiting to send again. */
export function formValues(source: Partial<CustomerRequest> | undefined): Values {
  return {
    name: source?.customerName ?? '',
    type: source?.customerType ?? '',
    taxOffice: source?.taxOffice ?? '',
    taxNumber: source?.taxNumber ?? '',
    contactPerson: source?.contactPerson ?? '',
    email: source?.email ?? '',
    phone: source?.phone ?? '',
    address: source?.address ?? '',
    city: source?.city ?? '',
  };
}
