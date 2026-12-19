import { parseDecimal } from '@/shared/format';

/** One line as typed: strings, read with parseDecimal when sent. */
export interface LineValues {
  itemId: string;
  quantity: string;
  price: string;
}

export const emptyLine: LineValues = { itemId: '', quantity: '', price: '' };

/** The typed lines, checked: null when one can't be sent, with the errors by line and field. */
export function readLines(
  lines: readonly LineValues[],
  messages: { required: string; number: string },
): { lines: { itemId: number; quantity: number; price: number | null }[] | null; errors: LineErrors[] } {
  const errors = lines.map((line) => {
    const found: LineErrors = {};
    const quantity = parseDecimal(line.quantity);
    const price = parseDecimal(line.price);
    if (!line.itemId) found.itemId = messages.required;
    if (quantity === null) found.quantity = messages.required;
    else if (Number.isNaN(quantity)) found.quantity = messages.number;
    if (price !== null && Number.isNaN(price)) found.price = messages.number;
    return found;
  });
  if (errors.some((found) => Object.keys(found).length > 0)) return { lines: null, errors };
  return {
    lines: lines.map((line) => ({
      itemId: Number(line.itemId),
      quantity: parseDecimal(line.quantity)!,
      price: parseDecimal(line.price),
    })),
    errors,
  };
}

export type LineErrors = Partial<Record<keyof LineValues, string>>;
