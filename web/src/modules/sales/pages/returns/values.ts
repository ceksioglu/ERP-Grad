import type { components } from '@/shared/api/generated/schema';
import type { Invoice } from '../invoices/values';

export type ReturnRequest = components['schemas']['CustomerReturnInput'];
export type CreditNote = components['schemas']['CreditNoteView'];
export type RefundRequest = components['schemas']['RefundInput'];

type InvoiceLine = Invoice['lines'][number];

/** How much of an invoice's line can still come back. */
export const returnable = (line: InvoiceLine) =>
  // Quantities have 3 decimals; subtracting them as numbers can leave a tail.
  Math.max(Math.round((line.quantity - line.returnedQuantity) * 1000) / 1000, 0);

export const canReturn = (invoice: Invoice) =>
  invoice.status === 'ISSUED' && invoice.lines.some((line) => returnable(line) > 0);

/** The customer paid more than is due after a credit, so money goes back to them. */
export const canRefund = (invoice: Invoice) => invoice.balanceDue < 0;
