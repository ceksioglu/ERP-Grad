import type { components } from '@/shared/api/generated/schema';
import type { BadgeTone } from '@/shared/ui';

export type LateOrderRow = components['schemas']['LateOrderRow'];
export type WeeklyProductionRow = components['schemas']['WeeklyProductionRow'];
export type ProductionReceiptRow = components['schemas']['ProductionReceiptRow'];

export const lateKinds = ['OVERDUE', 'FINISHED_LATE'] as const;
export type LateKind = (typeof lateKinds)[number];

/** An order still open past its finish is the urgent kind; one that finished late is history. */
export function lateTone(kind: string): BadgeTone {
  return kind === 'OVERDUE' ? 'danger' : 'warning';
}

/** An id from the address, or undefined for anything that isn't one. */
export function idFilter(value: string): number | undefined {
  const id = Number(value);
  return Number.isInteger(id) && id > 0 ? id : undefined;
}

/** A day from the address (YYYY-MM-DD), or undefined for anything that isn't one. */
export function dayFilter(value: string): string | undefined {
  return /^\d{4}-\d{2}-\d{2}$/.test(value) && !Number.isNaN(Date.parse(`${value}T00:00:00Z`)) ? value : undefined;
}

/** Today in the browser's time zone, as the API writes days. */
export function today(): string {
  const now = new Date();
  return toDay(new Date(Date.UTC(now.getFullYear(), now.getMonth(), now.getDate())));
}

/** The Monday of the week the day is in: the weekly report's weeks run Monday to Sunday. */
export function mondayOf(day: string): string {
  const date = new Date(`${day}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() - ((date.getUTCDay() + 6) % 7));
  return toDay(date);
}

export function addDays(day: string, days: number): string {
  const date = new Date(`${day}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return toDay(date);
}

function toDay(date: Date): string {
  return date.toISOString().slice(0, 10);
}
