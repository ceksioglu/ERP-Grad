import type { components } from '@/shared/api/generated/schema';

export type Supplier = components['schemas']['SupplierDetails'];
export type SupplierRequest = components['schemas']['SupplierRequest'];

/** The form's values: text as typed. */
export interface Values {
  name: string;
  taxOffice: string;
  taxNumber: string;
  contactPerson: string;
  email: string;
  phone: string;
  address: string;
  city: string;
  paymentTermsDays: string;
}

/** The form's values from a saved supplier, or from the request a pending save is waiting to send again. */
export function formValues(source: Partial<SupplierRequest> | undefined): Values {
  return {
    name: source?.supplierName ?? '',
    taxOffice: source?.taxOffice ?? '',
    taxNumber: source?.taxNumber ?? '',
    contactPerson: source?.contactPerson ?? '',
    email: source?.email ?? '',
    phone: source?.phone ?? '',
    address: source?.address ?? '',
    city: source?.city ?? '',
    paymentTermsDays: source?.paymentTermsDays == null ? '' : String(source.paymentTermsDays),
  };
}
