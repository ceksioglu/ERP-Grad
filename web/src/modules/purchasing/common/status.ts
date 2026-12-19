import type { BadgeTone } from '@/shared/ui';

/** The badge colour of each status code. The label always comes from the API (statusLabel). */
const tones: Record<string, BadgeTone> = {
  DRAFT: 'neutral',
  SUBMITTED: 'info',
  RECEIVED: 'info',
  APPROVED: 'success',
  SENT: 'info',
  CLOSED: 'neutral',
  REJECTED: 'danger',
  DISPUTED: 'warning',
  CANCELLED: 'neutral',
};

export function statusTone(status: string): BadgeTone {
  return tones[status] ?? 'neutral';
}

/** Today in the browser's time zone, as the API's dates are written (YYYY-MM-DD). */
export function today(): string {
  const now = new Date();
  const pad = (value: number) => String(value).padStart(2, '0');
  return `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`;
}

/** A whole number from the address or a select, or undefined. */
export function idFrom(value: string | null | undefined): number | undefined {
  const number = Number(value);
  return value && Number.isInteger(number) && number > 0 ? number : undefined;
}

/** The psql command that finds one goods receipt in the SQL report (database/reports/p2p/goods-receipts.sql). */
export function psqlCommand(receiptId: number): string {
  return `psql -v from= -v to= -v receipt_id=${receiptId} -f database/reports/p2p/goods-receipts.sql`;
}
