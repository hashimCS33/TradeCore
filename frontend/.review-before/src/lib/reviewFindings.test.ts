// Regressions for the 2026-12-11 code review findings.
import { describe, expect, it } from 'vitest';
import { normalizeNumericInput, parseNormalizedNumber } from '@/lib/digits';
import { salesFilterInputs, salesPeriodTag } from '@/lib/format';
import { getSalesTabIds } from '@/lib/rbac';
import { defaultUnitCost, evaluateReturnedLines, validateSupplierPayment } from '@/lib/validation';
import type { Product } from '@/types/trade';

describe('numeric input commas', () => {
  it('accepts commas only as thousands grouping', () => {
    expect(parseNormalizedNumber('1,500')).toBe(1500);
    expect(parseNormalizedNumber('1,234,567.5')).toBe(1234567.5);
    expect(parseNormalizedNumber('١٬٤٨٠٫٢٥')).toBe(1480.25);
  });

  it.each(['12,50', '18,5', '1,00', '0,500', '1,2345', '1.5,000', ',500', '500,'])(
    'rejects %s instead of dropping the comma',
    (raw) => {
      expect(Number.isNaN(parseNormalizedNumber(raw))).toBe(true);
      expect(normalizeNumericInput(raw)).toContain(',');
    },
  );

  it('blocks a decimal-comma payment at validation', () => {
    expect(validateSupplierPayment('12,50', 'USD')).not.toBe('');
  });
});

describe('purchase line unit cost default', () => {
  const product = { iqdCost: 4500, usdCost: 0 } as Product;

  it('uses the recorded cost in the invoice currency', () => {
    expect(defaultUnitCost(product, 'IQD')).toBe('4500');
  });

  it('stays empty when no cost exists, never an invented value', () => {
    expect(defaultUnitCost(product, 'USD')).toBe('');
    expect(defaultUnitCost({ iqdCost: 0, usdCost: 0 } as Product, 'IQD')).toBe('');
    expect(defaultUnitCost(undefined, 'IQD')).toBe('');
  });
});

describe('sales tabs per role', () => {
  it('offers the new-invoice tab only to roles that can create a sale', () => {
    expect(getSalesTabIds('Owner')).toEqual(['new-sale', 'invoices', 'customers']);
    expect(getSalesTabIds('SalesClerk')).toEqual(['new-sale', 'invoices', 'customers']);
    expect(getSalesTabIds('WarehouseManager')).toEqual(['invoices']);
    expect(getSalesTabIds('PlatformAdmin')).toEqual(['invoices', 'customers']);
  });
});

describe('sales report period', () => {
  it('restores the date and month the figures were filtered by', () => {
    expect(salesFilterInputs('daily', '2026-12-01', '2026-12-11')).toEqual({ day: '2026-12-01', month: '2026-12' });
    expect(salesFilterInputs('monthly', '2026-11', '2026-12-11')).toEqual({ day: '2026-11-01', month: '2026-11' });
    expect(salesFilterInputs('all', null, '2026-12-11')).toEqual({ day: '2026-12-11', month: '2026-12' });
  });

  it('tags an export with the period of its figures', () => {
    expect(salesPeriodTag('daily', '2026-12-01')).toBe('2026-12-01');
    expect(salesPeriodTag('monthly', '2026-11')).toBe('2026-11');
    expect(salesPeriodTag(undefined, null)).toBe('all');
  });
});

describe('supplier return quantities', () => {
  const lines = [
    { productId: 'a', quantity: 10 },
    { productId: 'b', quantity: 4 },
  ];
  const available = { a: 7, b: 4 };
  const evaluate = (raw: Record<string, string>) => evaluateReturnedLines({ lines, rawQtys: raw, available });

  it('sends only the quantities entered', () => {
    expect(evaluate({ a: '٣', b: '' })).toEqual({ error: '', returnedLines: [{ productId: 'a', returnedQuantity: 3 }] });
    expect(evaluate({})).toEqual({ error: '', returnedLines: [] });
  });

  it.each([
    ['more than invoiced', { b: '5' }],
    ['more than in stock', { a: '8' }],
    ['negative', { a: '-1' }],
    ['not a number', { a: '2,5' }],
    ['too precise', { a: '1.2345' }],
  ])('refuses a quantity that is %s', (_label, raw) => {
    const result = evaluate(raw);
    expect(result.error).not.toBe('');
    expect(result.returnedLines).toEqual([]);
  });
});
