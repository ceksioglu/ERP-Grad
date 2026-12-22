/**
 * Turkish tax numbers, checked as the API checks them (src/Erp.Core/Features/MasterData/TaxNumbers.cs, with the same
 * test numbers): a company has a 10-digit VKN, a person an 11-digit TC kimlik no. Both end in check digits, so most
 * typing mistakes show before saving.
 */

const digits = (number: string, length: number) => number.length === length && /^\d+$/.test(number);

/** A vergi kimlik numarası: 10 digits, the last one a check digit over the first nine. */
export function isValidVkn(number: string): boolean {
  if (!digits(number, 10)) return false;
  let sum = 0;
  for (let i = 0; i < 9; i++) {
    const shifted = (Number(number[i]) + 9 - i) % 10;
    sum += shifted === 9 ? 9 : (shifted * (1 << (9 - i))) % 9;
  }
  return (10 - (sum % 10)) % 10 === Number(number[9]);
}

/** A TC kimlik numarası: 11 digits, not starting with 0, the last two check digits. */
export function isValidTckn(number: string): boolean {
  if (!digits(number, 11) || number[0] === '0') return false;
  const d = [...number].map(Number);
  const odd = d[0]! + d[2]! + d[4]! + d[6]! + d[8]!;
  const even = d[1]! + d[3]! + d[5]! + d[7]!;
  const tenth = (((odd * 7 - even) % 10) + 10) % 10;
  return tenth === d[9] && d.slice(0, 10).reduce((a, b) => a + b, 0) % 10 === d[10];
}

/** What's wrong with a tax number, or null when it's fine: its shape, or its check digits. */
export type TaxNumberProblem = 'tcknShape' | 'vknShape' | 'checkDigits';

/** Checks a person's TC kimlik no or a company's VKN, already trimmed. */
export function taxNumberProblem(number: string, person: boolean): TaxNumberProblem | null {
  if (person) {
    if (!digits(number, 11) || number[0] === '0') return 'tcknShape';
    return isValidTckn(number) ? null : 'checkDigits';
  }
  if (!digits(number, 10)) return 'vknShape';
  return isValidVkn(number) ? null : 'checkDigits';
}
