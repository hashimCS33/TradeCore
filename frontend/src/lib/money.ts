import { normalizeNumericInput } from '@/lib/digits';
import type { Currency } from '@/types/trade';

/**
 * TradeCore Frontend Mock-Preview Financial Precision & Rounding Policy (BUG-015).
 *
 * NOTE: Authoritative financial calculations (MWAC costing, invoice totals,
 * ledger postings, and authorization) remain server-side in Phase 4 ASP.NET Core
 * using SQL Server decimal(18,2) / decimal(18,3). This module defines deterministic
 * integer minor-unit arithmetic for frontend mock previews and validation:
 *
 * - IQD (Iraqi Dinar): 0 decimal places (whole dinars, factor = 1).
 *   Fractional dinars are rejected on user input; computed values round half-away-from-zero.
 * - USD (US Dollar): 2 decimal places (cents, factor = 100).
 *   More than 2 decimal places are rejected on user input; computed values use
 *   exact integer-cent arithmetic with half-away-from-zero rounding to eliminate
 *   IEEE-754 floating-point drift (e.g. 0.1 + 0.2 = 0.30, never 0.30000000000000004).
 */

export const CURRENCY_PRECISION: Readonly<
  Record<Currency, { decimals: number; factor: number; label: string }>
> = {
  IQD: { decimals: 0, factor: 1, label: 'د.ع' },
  USD: { decimals: 2, factor: 100, label: '$' },
};

export function roundHalfAwayFromZero(value: number, decimals: number): number {
  if (!Number.isFinite(value)) return 0;
  const factor = Math.pow(10, decimals);
  const scaled = Math.abs(value) * factor;
  // Add tiny epsilon to avoid binary representation loss on exact .5 midpoints (e.g. 1.005 * 100)
  const rounded = Math.floor(scaled + 0.5 + 1e-12) / factor;
  return value < 0 ? -rounded : rounded;
}

export function toMinorUnits(value: number, currency: Currency): number {
  if (!Number.isFinite(value)) return 0;
  const { factor } = CURRENCY_PRECISION[currency];
  return Math.round(roundHalfAwayFromZero(value * factor, 0));
}

export function fromMinorUnits(minorUnits: number, currency: Currency): number {
  if (!Number.isFinite(minorUnits)) return 0;
  const { factor } = CURRENCY_PRECISION[currency];
  return minorUnits / factor;
}

export function roundMoney(value: number, currency: Currency): number {
  return fromMinorUnits(toMinorUnits(value, currency), currency);
}

export function multiplyLineMinor(
  qty: number,
  unitPrice: number,
  currency: Currency,
): number {
  if (!Number.isFinite(qty) || !Number.isFinite(unitPrice)) return 0;
  const unitMinor = toMinorUnits(unitPrice, currency);
  return Math.round(roundHalfAwayFromZero(qty * unitMinor, 0));
}

export function hasExcessPrecision(raw: string, currency: Currency): boolean {
  const trimmed = normalizeNumericInput(raw);
  if (!trimmed) return false;
  const normalized = trimmed.startsWith('-') || trimmed.startsWith('+') ? trimmed.slice(1) : trimmed;
  const dotIdx = normalized.indexOf('.');
  if (dotIdx === -1) return false;
  const fracPart = normalized.slice(dotIdx + 1).replace(/0+$/, '');
  const { decimals } = CURRENCY_PRECISION[currency];
  return fracPart.length > decimals;
}

export function hasExcessRatePrecision(raw: string): boolean {
  const trimmed = normalizeNumericInput(raw);
  if (!trimmed) return false;
  const normalized = trimmed.startsWith('-') || trimmed.startsWith('+') ? trimmed.slice(1) : trimmed;
  const dotIdx = normalized.indexOf('.');
  if (dotIdx === -1) return false;
  const fracPart = normalized.slice(dotIdx + 1).replace(/0+$/, '');
  return fracPart.length > 4;
}
