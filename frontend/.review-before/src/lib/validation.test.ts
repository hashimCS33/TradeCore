import { describe, expect, it } from 'vitest';
import {
  getProductStock,
  INITIAL_CUSTOMERS,
  INITIAL_LEDGER_ENTRIES,
  INITIAL_PRODUCTS,
  INITIAL_PURCHASES,
  INITIAL_SALES_INVOICES,
  INITIAL_SUPPLIERS,
} from '@/data/mockTradeData';
import { buildCsvContent, sanitizeCsvCell } from '@/lib/csvExport';
import { normalizeNumericInput, parseNormalizedNumber } from '@/lib/digits';
import { formatMoney } from '@/lib/format';
import { StableIdempotencyKeyStore } from '@/lib/idempotency';
import { resolveWhatsAppConfig } from '@/lib/publicConfig';
import {
  canApproveCreditOverride,
  canArchiveParty,
  canCreateSalesOrReceipts,
  canManageCatalog,
  canManagePurchases,
  canRecordSupplierPayment,
  canReturnSales,
  canVoidOrReturnPurchase,
  getArabicRoleLabel,
  getVisibleHubs,
} from '@/lib/rbac';
import {
  applyAddCustomer,
  applyAddProduct,
  applyAddSupplier,
  applyPurchaseAction,
  applyPurchaseTransaction,
  applyReceiptTransaction,
  applySalesReturn,
  applySaleTransaction,
  applyStocktakeApproval,
  applyTransferTransaction,
  computeReceivablesTotals,
  computeWarehouseValuation,
  type MockTradeState,
} from '@/lib/mockState';
import {
  fromMinorUnits,
  hasExcessPrecision,
  hasExcessRatePrecision,
  multiplyLineMinor,
  roundHalfAwayFromZero,
  roundMoney,
  toMinorUnits,
} from '@/lib/money';
import {
  evaluatePurchaseInvoice,
  evaluateSalesInvoice,
  filterLedgerEntries,
  lookupBarcode,
  validateExchangeRate,
  validateNewProduct,
  validateReceiptAmount,
  validateStocktakeCounts,
  validateSupplierPayment,
  validateTransfer,
} from '@/lib/validation';

function makeFreshState(): MockTradeState {
  return {
    products: INITIAL_PRODUCTS.map((p) => ({
      ...p,
      stockByWarehouse: { ...p.stockByWarehouse },
    })),
    customers: INITIAL_CUSTOMERS.map((c) => ({
      ...c,
      statementRows: [...c.statementRows],
    })),
    suppliers: INITIAL_SUPPLIERS.map((s) => ({ ...s })),
    salesInvoices: INITIAL_SALES_INVOICES.map((inv) => ({ ...inv, lines: [...inv.lines] })),
    purchases: INITIAL_PURCHASES.map((pur) => ({ ...pur })),
    ledgerEntries: [...INITIAL_LEDGER_ENTRIES],
    stocktakeApproved: false,
    nextInvoiceNumber: 413,
    nextPurchaseNumber: 96,
    nextReceiptNumber: 190,
  };
}

describe('TradeCore Gate 3 — Full BUG-001..BUG-015 & MVP Workflow Regression Tests', () => {
  const overLimitCustomer = INITIAL_CUSTOMERS[0]!;
  const safeCustomer = INITIAL_CUSTOMERS[2]!;

  it('BUG-001: rejects negative & excess invoice payments and negative/zero receipts', () => {
    const negPay = evaluateSalesInvoice({
      lines: [{ productId: 'oil', qty: 10 }],
      catalog: INITIAL_PRODUCTS,
      customer: safeCustomer,
      warehouseId: 'wh-1',
      currency: 'IQD',
      paidRaw: '-50000',
      overrideApproved: false,
    });
    expect(negPay.canSubmit).toBe(false);
    expect(negPay.paidError).toContain('سالباً');

    const excessPay = evaluateSalesInvoice({
      lines: [{ productId: 'oil', qty: 10 }],
      catalog: INITIAL_PRODUCTS,
      customer: safeCustomer,
      warehouseId: 'wh-1',
      currency: 'IQD',
      paidRaw: '999999999',
      overrideApproved: false,
    });
    expect(excessPay.canSubmit).toBe(false);

    expect(validateReceiptAmount('-1000', 'IQD')).not.toBe('');
    expect(validateReceiptAmount('0', 'IQD')).not.toBe('');
    expect(validateReceiptAmount('500000', 'IQD')).toBe('');
    expect(validateSupplierPayment('-500', 'IQD')).not.toBe('');
  });

  it('BUG-002: rejects same-warehouse, negative/zero/excess transfer qty and executes atomic transfer', () => {
    expect(
      validateTransfer({ fromWh: 'wh-1', toWh: 'wh-1', productId: 'oil', qtyRaw: '5', catalog: INITIAL_PRODUCTS }).valid,
    ).toBe(false);
    expect(
      validateTransfer({ fromWh: 'wh-1', toWh: 'wh-2', productId: 'oil', qtyRaw: '-5', catalog: INITIAL_PRODUCTS }).valid,
    ).toBe(false);
    expect(
      validateTransfer({ fromWh: 'wh-1', toWh: 'wh-2', productId: 'oil', qtyRaw: '0', catalog: INITIAL_PRODUCTS }).valid,
    ).toBe(false);
    expect(
      validateTransfer({ fromWh: 'wh-2', toWh: 'wh-1', productId: 'oil', qtyRaw: '20', catalog: INITIAL_PRODUCTS }).valid,
    ).toBe(false);

    const res = applyTransferTransaction(makeFreshState(), {
      fromWh: 'wh-1',
      toWh: 'wh-2',
      productId: 'oil',
      qtyRaw: '10',
    });
    expect(res.ok).toBe(true);
    if (!res.ok) return;
    const oil = res.state.products.find((p) => p.id === 'oil')!;
    expect(getProductStock(oil, 'wh-1')).toBe(49);
    expect(getProductStock(oil, 'wh-2')).toBe(22);
  });

  it('BUG-003 & BUG-005: calculates dynamic multi-item totals with strict IQD/USD separation', () => {
    const iqd = evaluateSalesInvoice({
      lines: [
        { productId: 'oil', qty: 10 },
        { productId: 'sug', qty: 2 },
      ],
      catalog: INITIAL_PRODUCTS,
      customer: safeCustomer,
      warehouseId: 'wh-1',
      currency: 'IQD',
      paidRaw: '0',
      overrideApproved: false,
    });
    expect(iqd.total).toBe(940000);
    expect(formatMoney(iqd.total, 'IQD')).toBe('940,000 د.ع');

    const usd = evaluateSalesInvoice({
      lines: [
        { productId: 'oil', qty: 10 },
        { productId: 'sug', qty: 2 },
      ],
      catalog: INITIAL_PRODUCTS,
      customer: safeCustomer,
      warehouseId: 'wh-1',
      currency: 'USD',
      paidRaw: '0',
      overrideApproved: false,
    });
    expect(usd.total).toBe(717);
    expect(formatMoney(usd.total, 'USD')).toBe('$717.00');
  });

  it('BUG-004 & Sales Return: stores per-invoice print lines and restores stock/balance on return', () => {
    const s0 = makeFreshState();
    const sale = applySaleTransaction(s0, {
      customerId: 'cust-3',
      warehouseId: 'wh-1',
      currency: 'IQD',
      lines: [{ productId: 'oil', qty: 5 }],
      paidRaw: '0',
      overrideApproved: false,
    });
    expect(sale.ok).toBe(true);
    if (!sale.ok) return;
    expect(sale.record.lines[0]?.qty).toBe(5);
    expect(getProductStock(sale.state.products.find((p) => p.id === 'oil')!, 'wh-1')).toBe(54);

    const ret = applySalesReturn(sale.state, sale.record.id);
    expect(ret.ok).toBe(true);
    if (!ret.ok) return;
    expect(getProductStock(ret.state.products.find((p) => p.id === 'oil')!, 'wh-1')).toBe(59);
    expect(ret.state.customers.find((c) => c.id === 'cust-3')!.iqdBal).toBe(0);
  });

  it('BUG-006: filters dashboard ledger by tab and live search accurately', () => {
    expect(filterLedgerEntries(INITIAL_LEDGER_ENTRIES, 'all', '')).toHaveLength(4);
    expect(filterLedgerEntries(INITIAL_LEDGER_ENTRIES, 'iqd', '')).toHaveLength(2);
    expect(filterLedgerEntries(INITIAL_LEDGER_ENTRIES, 'usd', '')).toHaveLength(2);
    expect(filterLedgerEntries(INITIAL_LEDGER_ENTRIES, 'risk', '')).toHaveLength(1);
    expect(filterLedgerEntries(INITIAL_LEDGER_ENTRIES, 'all', 'الفرات')).toHaveLength(1);
    expect(filterLedgerEntries(INITIAL_LEDGER_ENTRIES, 'all', 'zzzzzz')).toHaveLength(0);
  });

  it('BUG-007: blocks over-limit credit invoice until explicit Owner override is approved', () => {
    const blocked = evaluateSalesInvoice({
      lines: [{ productId: 'oil', qty: 10 }],
      catalog: INITIAL_PRODUCTS,
      customer: overLimitCustomer,
      warehouseId: 'wh-1',
      currency: 'IQD',
      paidRaw: '0',
      overrideApproved: false,
    });
    expect(blocked.overLimit).toBe(true);
    expect(blocked.canSubmit).toBe(false);

    const allowed = evaluateSalesInvoice({
      lines: [{ productId: 'oil', qty: 10 }],
      catalog: INITIAL_PRODUCTS,
      customer: overLimitCustomer,
      warehouseId: 'wh-1',
      currency: 'IQD',
      paidRaw: '0',
      overrideApproved: true,
    });
    expect(allowed.canSubmit).toBe(true);
  });

  it('BUG-008: evaluates & posts multi-item purchases, adds warehouse stock & updates supplier payables', () => {
    const bad = evaluatePurchaseInvoice({
      lines: [{ productId: 'oil', qty: 0, unitCost: 71500 }],
      catalog: INITIAL_PRODUCTS,
      supplier: INITIAL_SUPPLIERS[0],
      warehouseId: 'wh-1',
      currency: 'IQD',
      paidRaw: '0',
    });
    expect(bad.canSubmit).toBe(false);

    const s0 = makeFreshState();
    const res = applyPurchaseTransaction(s0, {
      supplierId: 'sup-2',
      warehouseId: 'wh-2',
      currency: 'USD',
      lines: [
        { productId: 'oil', qty: 10, unitCost: 54.5 },
        { productId: 'tea', qty: 5, unitCost: 78.0 },
      ],
      paidRaw: '500',
    });
    expect(res.ok).toBe(true);
    if (!res.ok) return;
    expect(res.record.total).toBe(935);
    expect(res.record.remaining).toBe(435);
    expect(getProductStock(res.state.products.find((p) => p.id === 'oil')!, 'wh-2')).toBe(22);
    expect(res.state.suppliers.find((s) => s.id === 'sup-2')!.usdPayable).toBe(2635);

    const voided = applyPurchaseAction(res.state, res.record.id, 'void');
    expect(voided.ok).toBe(true);
    if (!voided.ok) return;
    expect(voided.record.status).toBe('voided');
  });

  it('BUG-009: validates Product/Customer/Supplier CRUD modals and stocktaking approval book sync', () => {
    const s0 = makeFreshState();
    expect(
      applyAddProduct(s0, { name: 'A', sku: 'S', barcode: '6281001000241', priceRaw: '1000', uom: 'x' }).ok,
    ).toBe(false); // duplicate barcode
    expect(applyAddCustomer(s0, { name: 'C', iqdLimitRaw: '-100', usdLimitRaw: '0' }).ok).toBe(false);
    expect(applyAddSupplier(s0, { name: '   ', contact: '' }).ok).toBe(false);

    expect(
      validateStocktakeCounts({ counts: { oil: '-1', tea: '32' }, catalog: s0.products, warehouseId: 'wh-1' }).valid,
    ).toBe(false);
    expect(
      validateStocktakeCounts({ counts: { oil: '59', tea: '32' }, catalog: s0.products, warehouseId: 'wh-1' })
        .hasVariances,
    ).toBe(false);

    const approved = applyStocktakeApproval(s0, 'wh-1', { oil: '55', tea: '32' });
    expect(approved.ok).toBe(true);
    if (!approved.ok) return;
    expect(getProductStock(approved.state.products.find((p) => p.id === 'oil')!, 'wh-1')).toBe(55);
    expect(approved.state.stocktakeApproved).toBe(true);
    // Double approval blocked
    expect(applyStocktakeApproval(approved.state, 'wh-1', { oil: '50', tea: '32' }).ok).toBe(false);
  });

  it('BUG-010: updates live per-line subtotals and blocks aggregated duplicate-line stock overflow', () => {
    const overflow = evaluateSalesInvoice({
      lines: [
        { productId: 'oil', qty: 40 },
        { productId: 'oil', qty: 30 },
      ],
      catalog: INITIAL_PRODUCTS,
      customer: safeCustomer,
      warehouseId: 'wh-1',
      currency: 'IQD',
      paidRaw: '0',
      overrideApproved: false,
    });
    expect(overflow.lineSubtotals[0]).toBe(3360000);
    expect(overflow.canSubmit).toBe(false);
    expect(overflow.linesError).toContain('70');
  });

  it('BUG-011: enforces warehouse-specific stock validation and rejects invalid warehouses', () => {
    expect(
      evaluateSalesInvoice({
        lines: [{ productId: 'oil', qty: 20 }],
        catalog: INITIAL_PRODUCTS,
        customer: safeCustomer,
        warehouseId: 'wh-2',
        currency: 'IQD',
        paidRaw: '0',
        overrideApproved: false,
      }).canSubmit,
    ).toBe(false);
    expect(
      evaluateSalesInvoice({
        lines: [{ productId: 'oil', qty: 1 }],
        catalog: INITIAL_PRODUCTS,
        customer: safeCustomer,
        warehouseId: 'wh-999',
        currency: 'IQD',
        paidRaw: '0',
        overrideApproved: false,
      }).canSubmit,
    ).toBe(false);
  });

  it('BUG-012: sequential sales deduct stock only from the selected warehouse and block excess follow-up sales', () => {
    const s0 = makeFreshState();
    const sale1 = applySaleTransaction(s0, {
      customerId: 'cust-3',
      warehouseId: 'wh-2',
      currency: 'IQD',
      lines: [{ productId: 'oil', qty: 10 }],
      paidRaw: '840000',
      overrideApproved: false,
    });
    expect(sale1.ok).toBe(true);
    if (!sale1.ok) return;
    expect(getProductStock(sale1.state.products.find((p) => p.id === 'oil')!, 'wh-2')).toBe(2);
    expect(getProductStock(sale1.state.products.find((p) => p.id === 'oil')!, 'wh-1')).toBe(59);

    expect(
      applySaleTransaction(sale1.state, {
        customerId: 'cust-3',
        warehouseId: 'wh-2',
        currency: 'IQD',
        lines: [{ productId: 'oil', qty: 5 }],
        paidRaw: '0',
        overrideApproved: false,
      }).ok,
    ).toBe(false);
  });

  it('BUG-013: rejects unknown product IDs explicitly without falling back to catalog[0]', () => {
    const res = evaluateSalesInvoice({
      lines: [{ productId: 'unknown-sku-xyz', qty: 2 }],
      catalog: INITIAL_PRODUCTS,
      customer: safeCustomer,
      warehouseId: 'wh-1',
      currency: 'IQD',
      paidRaw: '0',
      overrideApproved: false,
    });
    expect(res.canSubmit).toBe(false);
    expect(res.total).toBe(0);
    expect(res.linesError).toContain('unknown-sku-xyz');
  });

  it('BUG-014: sequential credit sales & receipts update customer balances and receivables consistently', () => {
    const s0 = makeFreshState();
    const sale1 = applySaleTransaction(s0, {
      customerId: 'cust-3',
      warehouseId: 'wh-1',
      currency: 'IQD',
      lines: [{ productId: 'oil', qty: 40 }],
      paidRaw: '0',
      overrideApproved: false,
    });
    expect(sale1.ok).toBe(true);
    if (!sale1.ok) return;
    expect(sale1.state.customers.find((c) => c.id === 'cust-3')!.iqdBal).toBe(3360000);
    expect(computeReceivablesTotals(sale1.state.customers).iqd).toBe(10160000);

    const receipt = applyReceiptTransaction(sale1.state, {
      customerId: 'cust-3',
      currency: 'IQD',
      amountRaw: '1000000',
    });
    expect(receipt.ok).toBe(true);
    if (!receipt.ok) return;
    expect(receipt.state.customers.find((c) => c.id === 'cust-3')!.iqdBal).toBe(2360000);
    expect(computeReceivablesTotals(receipt.state.customers).iqd).toBe(9160000);
  });

  it('BUG-015: enforces explicit precision and half-away-from-zero rounding policy', () => {
    expect(roundHalfAwayFromZero(1.005, 2)).toBe(1.01);
    expect(roundMoney(84000.5, 'IQD')).toBe(84001);
    expect(fromMinorUnits(toMinorUnits(0.1, 'USD') + toMinorUnits(0.2, 'USD'), 'USD')).toBe(0.3);
    expect(fromMinorUnits(multiplyLineMinor(3, 19.99, 'USD'), 'USD')).toBe(59.97);
    expect(hasExcessPrecision('100.5', 'IQD')).toBe(true);
    expect(hasExcessPrecision('10.125', 'USD')).toBe(true);
  });

  it('US-13 & US-15: barcode lookup and separate IQD/USD MWAC warehouse valuation', () => {
    expect(lookupBarcode(INITIAL_PRODUCTS, '6281003000127')?.id).toBe('tea');
    expect(lookupBarcode(INITIAL_PRODUCTS, '999999')).toBeNull();

    const vals = computeWarehouseValuation(INITIAL_PRODUCTS);
    expect(vals).toHaveLength(3);
    expect(vals[0]!.iqdValue).toBeGreaterThan(0);
    expect(vals[0]!.usdValue).toBeGreaterThan(0);
  });

  it('Gate 7 Audit: generates UTF-8 BOM CSV and neutralizes formula injection cells', () => {
    expect(sanitizeCsvCell('=SUM(A1:A5)')).toBe("'=SUM(A1:A5)");
    expect(sanitizeCsvCell('+cmd|calc')).toBe("'+cmd|calc");
    expect(sanitizeCsvCell('-100')).toBe("'-100");
    expect(sanitizeCsvCell('@IMPORT')).toBe("'@IMPORT");
    expect(sanitizeCsvCell('  =1+1')).toBe("'  =1+1");
    expect(sanitizeCsvCell('مخزن, "المركز"')).toBe('"مخزن, ""المركز"""');

    const csv = buildCsvContent(
      ['المخزن', 'التقييم (IQD)', 'التقييم (USD)'],
      [['مخزن جميلة المركزي', 4500000, 1200.5]],
    );
    expect(csv.startsWith('\uFEFF')).toBe(true);
    expect(csv).toContain('التقييم (IQD),التقييم (USD)');
    expect(csv).toContain('مخزن جميلة المركزي,4500000,1200.5');
  });

  it('Gate 7 Audit: reuses identical Idempotency-Key on retry and rotates on payload change or reset', () => {
    let seq = 0;
    const store = new StableIdempotencyKeyStore(() => `uuid-${++seq}`);

    const fp1 = JSON.stringify({ customerId: 'c1', amount: '50000' });
    const k1 = store.getKey(fp1);
    const k1Retry = store.getKey(fp1);
    expect(k1).toBe('uuid-1');
    expect(k1Retry).toBe('uuid-1');

    // Payload change rotates key
    const k2 = store.getKey(JSON.stringify({ customerId: 'c1', amount: '75000' }));
    expect(k2).toBe('uuid-2');

    // Explicit reset after 2xx success rotates key even for identical next draft
    store.reset();
    const k3 = store.getKey(JSON.stringify({ customerId: 'c1', amount: '75000' }));
    expect(k3).toBe('uuid-3');
  });

  it('Gate 7 Audit: validates exchange-rate precision (<= 4 decimals) and explicit USD price', () => {
    expect(hasExcessRatePrecision('1480.1234')).toBe(false);
    expect(hasExcessRatePrecision('1480.12345')).toBe(true);

    expect(validateExchangeRate('', false)).toBe('');
    expect(validateExchangeRate('', true)).not.toBe('');
    expect(validateExchangeRate('1', true)).not.toBe('');
    expect(validateExchangeRate('1480.12345', true)).not.toBe('');
    expect(validateExchangeRate('1480.1234', true)).toBe('');

    const badUsdProd = validateNewProduct({
      name: 'صنف جديد',
      sku: 'NEW-1',
      barcode: '',
      priceRaw: '15000',
      usdPriceRaw: '10.123',
      catalog: INITIAL_PRODUCTS,
    });
    expect(badUsdProd.field).toBe('usdPrice');

    const okProd = validateNewProduct({
      name: 'صنف جديد',
      sku: 'NEW-1',
      barcode: '',
      priceRaw: '15000',
      usdPriceRaw: '10.25',
      catalog: INITIAL_PRODUCTS,
    });
    expect(okProd.error).toBe('');
  });

  it('Owner Acceptance: RBAC capability matrix and Arabic role labels match backend roles', () => {
    expect(getArabicRoleLabel('Owner')).toBe('المالك');
    expect(getArabicRoleLabel('WarehouseManager')).toBe('مدير المخزن');
    expect(getArabicRoleLabel('SalesClerk')).toBe('موظف المبيعات');

    expect(canManageCatalog('Owner')).toBe(true);
    expect(canManageCatalog('WarehouseManager')).toBe(true);
    expect(canManageCatalog('SalesClerk')).toBe(false);

    expect(canManagePurchases('SalesClerk')).toBe(false);
    expect(canVoidOrReturnPurchase('WarehouseManager')).toBe(false);
    expect(canVoidOrReturnPurchase('Owner')).toBe(true);
    expect(canRecordSupplierPayment('SalesClerk')).toBe(false);
    expect(canApproveCreditOverride('SalesClerk')).toBe(false);
    expect(canArchiveParty('SalesClerk')).toBe(false);
    expect(canCreateSalesOrReceipts('SalesClerk')).toBe(true);
    expect(canCreateSalesOrReceipts('WarehouseManager')).toBe(false);
    expect(canReturnSales('SalesClerk')).toBe(false);
    expect(canReturnSales('WarehouseManager')).toBe(true);

    expect(getVisibleHubs('Owner')).toEqual(['dashboard', 'sales', 'purchases', 'inventory', 'reports']);
    expect(getVisibleHubs('SalesClerk')).toEqual(['dashboard', 'sales', 'inventory', 'reports']);
    expect(getVisibleHubs('WarehouseManager')).toEqual(['dashboard', 'sales', 'purchases', 'inventory', 'reports']);
  });

  it('Refined Direction C: normalizes Arabic-Indic & Persian digits in all numeric validators', () => {
    expect(normalizeNumericInput('٣٥')).toBe('35');
    expect(normalizeNumericInput('١٬٤٨٠٫٢٥')).toBe('1480.25');
    expect(parseNormalizedNumber('۱۲۰')).toBe(120);

    const arabicSale = evaluateSalesInvoice({
      lines: [{ productId: 'oil', qty: '٣٥' }],
      catalog: INITIAL_PRODUCTS,
      customer: safeCustomer,
      warehouseId: 'wh-1',
      currency: 'IQD',
      paidRaw: '١٠٠٠٠٠',
      overrideApproved: false,
    });
    expect(arabicSale.canSubmit).toBe(true);
    expect(arabicSale.total).toBe(35 * INITIAL_PRODUCTS[0]!.iqdPrice);
    expect(arabicSale.remaining).toBe(35 * INITIAL_PRODUCTS[0]!.iqdPrice - 100000);

    expect(validateReceiptAmount('٥٠٠٠٠', 'IQD')).toBe('');
    expect(validateExchangeRate('١٤٨٠٫٢٥', true)).toBe('');
    expect(validateExchangeRate('١٤٨٠٫١٢٣٤٥', true)).toContain('4 منازل');
  });

  it('ADR-005 Public Config: rejects placeholder WhatsApp numbers and formats valid numbers', () => {
    expect(resolveWhatsAppConfig(undefined).configured).toBe(false);
    expect(resolveWhatsAppConfig('07700000000').configured).toBe(false);
    expect(resolveWhatsAppConfig('9647700000000').configured).toBe(false);
    const valid = resolveWhatsAppConfig('+964 771 234 5678', 'مرحباً');
    expect(valid.configured).toBe(true);
    expect(valid.url).toContain('https://wa.me/9647712345678?text=');
  });
});
