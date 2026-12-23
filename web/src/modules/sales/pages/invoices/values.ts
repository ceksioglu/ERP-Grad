import type { components } from '@/shared/api/generated/schema';
import type { BadgeTone } from '@/shared/ui';
import type { Order, OrderLine } from '../orders/values';

export type Invoice = components['schemas']['InvoiceView'];
export type InvoiceSummary = components['schemas']['InvoiceHistoryItem'];
export type InvoiceRequest = components['schemas']['InvoiceInput'];
export type Payment = components['schemas']['PaymentHistoryItem'];
export type PaymentRequest = components['schemas']['PaymentInput'];
export type TakeBackRequest = components['schemas']['PaymentReversalInput'];

/** Today by the API's clock, which decides what's in the future. The browser's can be a day off. */
export const apiToday = (order: Order | undefined) => order?.lines[0]?.progress?.invoiceAsOfDate;

/** What has shipped and isn't invoiced yet. */
export const billable = (line: OrderLine) => line.progress?.availableToInvoiceQuantity ?? 0;

/** Whether an invoice can be issued for the order now. */
export const canInvoice = (order: Order) => order.lines.some((line) => line.progress?.canInvoice === true);

/** How long customers usually get to pay: where a new invoice's due date starts. */
const usualDays = 30;

/** The usual due date of an invoice issued on this day (YYYY-MM-DD). */
export function usualDueDate(issuedOn: string): string {
  const day = new Date(`${issuedOn}T00:00:00Z`);
  day.setUTCDate(day.getUTCDate() + usualDays);
  return day.toISOString().slice(0, 10);
}

/** Green once nothing is due any more. */
export function invoiceTone(invoice: { status: string; balanceDue: number }): BadgeTone {
  if (invoice.status !== 'ISSUED') return 'neutral';
  return invoice.balanceDue > 0 ? 'info' : 'success';
}

export const canPay = (invoice: Invoice) => invoice.status === 'ISSUED' && invoice.balanceDue > 0;

/** The payments that another one took back. */
export const takenBack = (payments: readonly Payment[]) =>
  new Set(payments.map((payment) => payment.reversesPaymentId).filter((id) => id != null));

/** A payment or refund can be corrected once. A reversal itself cannot be reversed. */
export const canTakeBack = (payment: Payment, payments: readonly Payment[]) =>
  (payment.paymentType === 'PAYMENT' || payment.paymentType === 'REFUND') &&
  payment.reversesPaymentId == null &&
  !takenBack(payments).has(payment.paymentId);
