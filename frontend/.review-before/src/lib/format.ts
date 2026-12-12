import { roundMoney } from '@/lib/money';
import type { Currency } from '@/types/trade';

export function formatMoney(value: number, currency: Currency): string {
  const rounded = roundMoney(value, currency);
  if (currency === 'USD') {
    return (
      '$' +
      rounded.toLocaleString('en-US', {
        minimumFractionDigits: 2,
        maximumFractionDigits: 2,
      })
    );
  }
  return `${rounded.toLocaleString('en-US')} د.ع`;
}

export function formatCompactAmount(value: number, currency: Currency): string {
  const rounded = roundMoney(value, currency);
  if (currency === 'USD') {
    return (
      '$' +
      rounded.toLocaleString('en-US', {
        minimumFractionDigits: 2,
        maximumFractionDigits: 2,
      })
    );
  }
  return rounded.toLocaleString('en-US');
}

/** Date and month picker values that match the period the sales figures were filtered by. */
export function salesFilterInputs(
  period: string | undefined,
  referenceDate: string | null | undefined,
  todayIso: string,
): { day: string; month: string } {
  if (period === 'daily' && referenceDate) return { day: referenceDate, month: referenceDate.slice(0, 7) };
  if (period === 'monthly' && referenceDate) return { day: `${referenceDate}-01`, month: referenceDate };
  return { day: todayIso, month: todayIso.slice(0, 7) };
}

/** Period label used in exports: the reference date of a filtered report, otherwise "all". */
export function salesPeriodTag(period: string | undefined, referenceDate: string | null | undefined): string {
  return period && period !== 'all' && referenceDate ? referenceDate : 'all';
}
