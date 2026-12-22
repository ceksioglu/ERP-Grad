import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import type { components } from '@/shared/api/generated/schema';
import { useFormat } from '@/shared/format';
import type { BadgeTone } from '@/shared/ui';

export type BomSummary = components['schemas']['BomSummary'];
export type Bom = components['schemas']['BomDetails'];
export type BomLine = components['schemas']['BomLineDetails'];
export type NewBomRequest = components['schemas']['NewBomRequest'];
export type BomRequest = components['schemas']['BomRequest'];
export type BomLineRequest = components['schemas']['BomLineRequest'];

/** BOMs and routings go through the same three statuses. */
export const revisionStatuses = ['DRAFT', 'APPROVED', 'OBSOLETE'] as const;
export type RevisionStatus = (typeof revisionStatuses)[number];

/** Drafts are still being worked on; production uses approved ones; obsolete ones are out of use. */
export function revisionTone(status: string): BadgeTone {
  return status === 'APPROVED' ? 'success' : status === 'DRAFT' ? 'info' : 'neutral';
}

/** "MM-0001 / A": an item's revision, unique in a list. */
export function revisionName(row: { itemCode: string; revision: string }): string {
  return `${row.itemCode} / ${row.revision}`;
}

/** "Jan 1, 2026 – Jun 30, 2026", or "From Jan 1, 2026" while open-ended. */
export function useInEffect() {
  const { t } = useTranslation();
  const format = useFormat();
  return (from: string, to: string | null | undefined) =>
    to ? `${format.date(from)} – ${format.date(to)}` : t('manufacturing:boms.openEnded', { date: format.date(from) });
}

/**
 * Line quantities are stored with 4 decimals (0.0040 m³ of board for a table leg), one more than the shared
 * formatters show. These show and fill in all four, so changing a line never rounds its quantity.
 */
export function useBomNumbers() {
  const { i18n } = useTranslation();
  const tag = i18n.language === 'tr' ? 'tr-TR' : 'en-US';
  return useMemo(() => {
    const shown = new Intl.NumberFormat(tag, { maximumFractionDigits: 4 });
    const input = new Intl.NumberFormat(tag, { maximumFractionDigits: 4, useGrouping: false });
    const percent = new Intl.NumberFormat(tag, { style: 'percent', maximumFractionDigits: 2 });
    return {
      quantity: (value: number, unit?: string) => (unit ? `${shown.format(value)} ${unit}` : shown.format(value)),
      input: (value: number | null | undefined) => (value == null ? '' : input.format(value)),
      /** 8% in English, %8 in Turkish. */
      percent: (value: number) => percent.format(value / 100),
    };
  }, [tag]);
}

/**
 * How much of a component one unit of the item takes, scrap included: the quantity per base quantity, plus the scrap,
 * divided by the base quantity. Production orders work out their materials the same way, then round the order's total
 * up. A quantity, not an amount of money, so the browser may work it out (docs/frontend-guide.md, section 6).
 */
export function perUnit(line: Pick<BomLine, 'quantityPer' | 'scrapPercent'>, baseQuantity: number): number {
  return (line.quantityPer * (1 + line.scrapPercent / 100)) / baseQuantity;
}

/** The BOM form's values: strings, as typed. The item is only chosen for a new BOM. */
export interface BomValues {
  itemId: string;
  baseQuantity: string;
  effectiveFrom: string;
  effectiveTo: string;
}

/** From a saved BOM, from a pending save's request, or a new BOM's: one unit, from today (left empty). */
export function bomValues(
  source: Partial<NewBomRequest> | undefined,
  format: { numberInput: (value: number | null | undefined) => string },
): BomValues {
  return {
    itemId: source?.itemId ? String(source.itemId) : '',
    baseQuantity: format.numberInput(source?.baseQuantity ?? 1),
    effectiveFrom: source?.effectiveFrom ?? '',
    effectiveTo: source?.effectiveTo ?? '',
  };
}

/** The line form's values. An empty scrap is none. */
export interface LineValues {
  componentId: string;
  quantityPer: string;
  scrapPercent: string;
}

export function lineValues(source: Partial<BomLineRequest> | undefined, input: (value: number) => string): LineValues {
  return {
    componentId: source?.componentItemId ? String(source.componentItemId) : '',
    quantityPer: source?.quantityPer != null ? input(source.quantityPer) : '',
    scrapPercent: source?.scrapPercent ? input(source.scrapPercent) : '',
  };
}

/** A saved line as the request that would save it again. */
export function lineRequest(line: BomLine): BomLineRequest {
  return { componentItemId: line.componentItemId, quantityPer: line.quantityPer, scrapPercent: line.scrapPercent };
}
