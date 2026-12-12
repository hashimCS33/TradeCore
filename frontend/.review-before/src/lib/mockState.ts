import { getWarehouseName, WAREHOUSES } from '@/data/mockTradeData';
import { fromMinorUnits, multiplyLineMinor, roundMoney, toMinorUnits } from '@/lib/money';
import {
  evaluatePurchaseInvoice,
  evaluateSalesInvoice,
  validateNewCustomer,
  validateNewProduct,
  validateNewSupplier,
  validateReceiptAmount,
  validateStocktakeCounts,
  validateSupplierPayment,
  validateTransfer,
} from '@/lib/validation';
import type {
  Currency,
  Customer,
  LedgerEntry,
  Product,
  PurchaseInvoiceRecord,
  PurchaseLineInput,
  SalesInvoiceLineInput,
  SalesInvoiceRecord,
  Supplier,
  WarehouseId,
  WarehouseStockSummary,
  WarehouseValuationRow,
} from '@/types/trade';

export interface MockTradeState {
  products: Product[];
  customers: Customer[];
  suppliers: Supplier[];
  salesInvoices: SalesInvoiceRecord[];
  purchases: PurchaseInvoiceRecord[];
  ledgerEntries: LedgerEntry[];
  stocktakeApproved: boolean;
  nextInvoiceNumber: number;
  nextPurchaseNumber: number;
  nextReceiptNumber: number;
}

export type TransactionResult<T = LedgerEntry> =
  | { ok: true; state: MockTradeState; record: T }
  | { ok: false; error: string };

export function applySaleTransaction(
  state: MockTradeState,
  params: {
    customerId: string;
    warehouseId: WarehouseId;
    currency: Currency;
    lines: ReadonlyArray<SalesInvoiceLineInput>;
    paidRaw: string;
    overrideApproved: boolean;
  },
): TransactionResult<SalesInvoiceRecord> {
  const customer = state.customers.find((c) => c.id === params.customerId);
  const evaluation = evaluateSalesInvoice({
    lines: params.lines,
    catalog: state.products,
    customer,
    warehouseId: params.warehouseId,
    currency: params.currency,
    paidRaw: params.paidRaw,
    overrideApproved: params.overrideApproved,
  });

  if (!evaluation.canSubmit || !customer) {
    return {
      ok: false,
      error:
        evaluation.linesError ||
        evaluation.paidError ||
        evaluation.creditError ||
        'بيانات الفاتورة غير صالحة.',
    };
  }

  const deductByProduct: Record<string, number> = {};
  for (const line of params.lines) {
    const qty = Number(line.qty);
    deductByProduct[line.productId] = (deductByProduct[line.productId] ?? 0) + qty;
  }

  const updatedProducts: Product[] = state.products.map((prod) => {
    const deduct = deductByProduct[prod.id];
    if (!deduct) return prod;
    return {
      ...prod,
      stockByWarehouse: {
        ...prod.stockByWarehouse,
        [params.warehouseId]: (prod.stockByWarehouse[params.warehouseId] ?? 0) - deduct,
      },
    };
  });

  const invId = `INV-2026-0${state.nextInvoiceNumber}`;
  const paidMinor = toMinorUnits(Number(params.paidRaw) || 0, params.currency);
  const paid = fromMinorUnits(paidMinor, params.currency);
  const remMinor = toMinorUnits(evaluation.remaining, params.currency);

  const updatedCustomers: Customer[] = state.customers.map((c) => {
    if (c.id !== customer.id) return c;
    const nextIqd =
      params.currency === 'IQD'
        ? fromMinorUnits(toMinorUnits(c.iqdBal, 'IQD') + remMinor, 'IQD')
        : c.iqdBal;
    const nextUsd =
      params.currency === 'USD'
        ? fromMinorUnits(toMinorUnits(c.usdBal, 'USD') + remMinor, 'USD')
        : c.usdBal;

    const nextRows =
      c.statementCurr === params.currency
        ? [
            ...c.statementRows,
            {
              date: '2026-12-07',
              description: `فاتورة بيع ${invId}`,
              debit: evaluation.total,
              credit: paid,
              balance: params.currency === 'USD' ? nextUsd : nextIqd,
            },
          ]
        : c.statementRows;

    return { ...c, iqdBal: nextIqd, usdBal: nextUsd, statementRows: nextRows };
  });

  const totalMinor = toMinorUnits(evaluation.total, params.currency);
  const paidPercent = totalMinor > 0 ? Math.round((paidMinor / totalMinor) * 100) : 0;
  const partyShort = customer.name.split('—')[0]?.trim() ?? customer.name;
  const partyCity = customer.city.split('—').pop()?.trim() ?? customer.city;

  const entry: LedgerEntry = {
    id: invId,
    partyName: partyShort,
    partyMeta: partyCity,
    initials: partyShort.slice(0, 2),
    currency: params.currency,
    total: evaluation.total,
    paidPercent,
    remaining: evaluation.remaining,
    statusLabel: evaluation.overLimit
      ? 'تجاوز الحد'
      : evaluation.remaining === 0
        ? 'مسدد نقداً'
        : 'آجل ضمن الحد',
    statusTone: evaluation.overLimit ? 'danger' : evaluation.remaining === 0 ? 'ok' : 'warn',
    tags: evaluation.overLimit
      ? [params.currency === 'USD' ? 'usd' : 'iqd', 'risk']
      : [params.currency === 'USD' ? 'usd' : 'iqd'],
    overrideApproved: evaluation.overLimit && params.overrideApproved,
  };

  const invoiceRecord: SalesInvoiceRecord = {
    id: invId,
    customerId: customer.id,
    customerName: customer.name,
    warehouseId: params.warehouseId,
    warehouseName: getWarehouseName(params.warehouseId),
    packSummary: `${params.lines.length} أصناف`,
    currency: params.currency,
    total: evaluation.total,
    paid,
    remaining: evaluation.remaining,
    overrideApproved: evaluation.overLimit && params.overrideApproved,
    lines: params.lines.map((l, idx) => {
      const prod = state.products.find((p) => p.id === l.productId)!;
      const unitPrice = params.currency === 'USD' ? prod.usdPrice : prod.iqdPrice;
      return {
        productId: prod.id,
        name: prod.name,
        qty: Number(l.qty),
        qtyLabel: `${l.qty} وحدة`,
        unitPrice,
        subtotal: evaluation.lineSubtotals[idx] ?? 0,
      };
    }),
  };

  return {
    ok: true,
    record: invoiceRecord,
    state: {
      ...state,
      products: updatedProducts,
      customers: updatedCustomers,
      salesInvoices: [invoiceRecord, ...state.salesInvoices],
      ledgerEntries: [entry, ...state.ledgerEntries],
      nextInvoiceNumber: state.nextInvoiceNumber + 1,
    },
  };
}

export function applySalesReturn(
  state: MockTradeState,
  invoiceId: string,
): TransactionResult<SalesInvoiceRecord> {
  const inv = state.salesInvoices.find((s) => s.id === invoiceId);
  if (!inv || inv.returned) {
    return { ok: false, error: 'الفاتورة غير موجودة أو تم إرجاعها مسبقاً.' };
  }

  const restoreByProd: Record<string, number> = {};
  for (const line of inv.lines) {
    restoreByProd[line.productId] = (restoreByProd[line.productId] ?? 0) + line.qty;
  }

  const updatedProducts = state.products.map((p) => {
    const add = restoreByProd[p.id];
    if (!add) return p;
    return {
      ...p,
      stockByWarehouse: {
        ...p.stockByWarehouse,
        [inv.warehouseId]: (p.stockByWarehouse[inv.warehouseId] ?? 0) + add,
      },
    };
  });

  const remMinor = toMinorUnits(inv.remaining, inv.currency);
  const updatedCustomers = state.customers.map((c) => {
    if (c.id !== inv.customerId) return c;
    const nextIqd =
      inv.currency === 'IQD'
        ? fromMinorUnits(toMinorUnits(c.iqdBal, 'IQD') - remMinor, 'IQD')
        : c.iqdBal;
    const nextUsd =
      inv.currency === 'USD'
        ? fromMinorUnits(toMinorUnits(c.usdBal, 'USD') - remMinor, 'USD')
        : c.usdBal;
    return { ...c, iqdBal: nextIqd, usdBal: nextUsd };
  });

  const updatedInv: SalesInvoiceRecord = { ...inv, returned: true };
  return {
    ok: true,
    record: updatedInv,
    state: {
      ...state,
      products: updatedProducts,
      customers: updatedCustomers,
      salesInvoices: state.salesInvoices.map((s) => (s.id === inv.id ? updatedInv : s)),
    },
  };
}

export function applyPurchaseTransaction(
  state: MockTradeState,
  params: {
    supplierId: string;
    warehouseId: WarehouseId;
    currency: Currency;
    lines: ReadonlyArray<PurchaseLineInput>;
    paidRaw: string;
  },
): TransactionResult<PurchaseInvoiceRecord> {
  const supplier = state.suppliers.find((s) => s.id === params.supplierId);
  const evaluation = evaluatePurchaseInvoice({
    lines: params.lines,
    catalog: state.products,
    supplier,
    warehouseId: params.warehouseId,
    currency: params.currency,
    paidRaw: params.paidRaw,
  });

  if (!evaluation.canSubmit || !supplier) {
    return { ok: false, error: evaluation.error || 'بيانات فاتورة الشراء غير صالحة.' };
  }

  const addByProd: Record<string, number> = {};
  for (const line of params.lines) {
    addByProd[line.productId] = (addByProd[line.productId] ?? 0) + Number(line.qty);
  }

  const updatedProducts = state.products.map((p) => {
    const add = addByProd[p.id];
    if (!add) return p;
    return {
      ...p,
      stockByWarehouse: {
        ...p.stockByWarehouse,
        [params.warehouseId]: (p.stockByWarehouse[params.warehouseId] ?? 0) + add,
      },
    };
  });

  const remMinor = toMinorUnits(evaluation.remaining, params.currency);
  const updatedSuppliers = state.suppliers.map((s) => {
    if (s.id !== supplier.id) return s;
    return {
      ...s,
      iqdPayable:
        params.currency === 'IQD'
          ? fromMinorUnits(toMinorUnits(s.iqdPayable, 'IQD') + remMinor, 'IQD')
          : s.iqdPayable,
      usdPayable:
        params.currency === 'USD'
          ? fromMinorUnits(toMinorUnits(s.usdPayable, 'USD') + remMinor, 'USD')
          : s.usdPayable,
    };
  });

  const purId = `PUR-2026-00${state.nextPurchaseNumber}`;
  const paidMinor = toMinorUnits(Number(params.paidRaw) || 0, params.currency);
  const paid = fromMinorUnits(paidMinor, params.currency);
  const totalMinor = toMinorUnits(evaluation.total, params.currency);
  const paidPercent = totalMinor > 0 ? Math.round((paidMinor / totalMinor) * 100) : 0;

  const purchaseRecord: PurchaseInvoiceRecord = {
    id: purId,
    supplierId: supplier.id,
    supplierName: supplier.name,
    warehouseId: params.warehouseId,
    warehouseName: getWarehouseName(params.warehouseId),
    currency: params.currency,
    total: evaluation.total,
    paid,
    remaining: evaluation.remaining,
    itemCount: params.lines.length,
    status: 'unallocated',
  };

  const entry: LedgerEntry = {
    id: purId,
    partyName: supplier.name,
    partyMeta: 'مورد',
    initials: supplier.name.slice(0, 2),
    currency: params.currency,
    total: evaluation.total,
    paidPercent,
    remaining: evaluation.remaining,
    statusLabel: evaluation.remaining > 0 ? 'ذمة مورد' : 'شراء نقدي',
    statusTone: evaluation.remaining > 0 ? 'warn' : 'ok',
    tags: [params.currency === 'USD' ? 'usd' : 'iqd'],
  };

  return {
    ok: true,
    record: purchaseRecord,
    state: {
      ...state,
      products: updatedProducts,
      suppliers: updatedSuppliers,
      purchases: [purchaseRecord, ...state.purchases],
      ledgerEntries: [entry, ...state.ledgerEntries],
      nextPurchaseNumber: state.nextPurchaseNumber + 1,
    },
  };
}

export function applyPurchaseAction(
  state: MockTradeState,
  purchaseId: string,
  action: 'void' | 'credit_note',
): TransactionResult<PurchaseInvoiceRecord> {
  const pur = state.purchases.find((p) => p.id === purchaseId);
  if (!pur || pur.status === 'voided' || pur.status === 'credit_note') {
    return { ok: false, error: 'تمت معالجة فاتورة الشراء هذه مسبقاً.' };
  }
  const updated: PurchaseInvoiceRecord = {
    ...pur,
    status: action === 'void' ? 'voided' : 'credit_note',
    remaining: action === 'void' ? 0 : pur.remaining,
  };
  const remMinor = toMinorUnits(pur.remaining, pur.currency);
  const updatedSuppliers =
    action === 'void'
      ? state.suppliers.map((s) => {
          if (s.id !== pur.supplierId) return s;
          return {
            ...s,
            iqdPayable:
              pur.currency === 'IQD'
                ? fromMinorUnits(Math.max(0, toMinorUnits(s.iqdPayable, 'IQD') - remMinor), 'IQD')
                : s.iqdPayable,
            usdPayable:
              pur.currency === 'USD'
                ? fromMinorUnits(Math.max(0, toMinorUnits(s.usdPayable, 'USD') - remMinor), 'USD')
                : s.usdPayable,
          };
        })
      : state.suppliers;

  return {
    ok: true,
    record: updated,
    state: {
      ...state,
      suppliers: updatedSuppliers,
      purchases: state.purchases.map((p) => (p.id === pur.id ? updated : p)),
    },
  };
}

export function applySupplierPayment(
  state: MockTradeState,
  params: { supplierId: string; currency: Currency; amountRaw: string },
): TransactionResult<LedgerEntry> {
  const supplier = state.suppliers.find((s) => s.id === params.supplierId);
  if (!supplier) return { ok: false, error: 'المورد غير موجود.' };
  const err = validateSupplierPayment(params.amountRaw, params.currency);
  if (err) return { ok: false, error: err };

  const amtMinor = toMinorUnits(Number(params.amountRaw), params.currency);
  const amt = fromMinorUnits(amtMinor, params.currency);
  const updatedSuppliers = state.suppliers.map((s) => {
    if (s.id !== supplier.id) return s;
    return {
      ...s,
      iqdPayable:
        params.currency === 'IQD'
          ? fromMinorUnits(toMinorUnits(s.iqdPayable, 'IQD') - amtMinor, 'IQD')
          : s.iqdPayable,
      usdPayable:
        params.currency === 'USD'
          ? fromMinorUnits(toMinorUnits(s.usdPayable, 'USD') - amtMinor, 'USD')
          : s.usdPayable,
    };
  });

  const payId = `SPAY-2026-0${state.nextReceiptNumber}`;
  const entry: LedgerEntry = {
    id: payId,
    partyName: supplier.name,
    partyMeta: 'مورد',
    initials: supplier.name.slice(0, 2),
    currency: params.currency,
    total: amt,
    paidPercent: 100,
    remaining: 0,
    statusLabel: 'سند صرف',
    statusTone: 'ok',
    tags: [params.currency === 'USD' ? 'usd' : 'iqd'],
  };

  return {
    ok: true,
    record: entry,
    state: {
      ...state,
      suppliers: updatedSuppliers,
      ledgerEntries: [entry, ...state.ledgerEntries],
      nextReceiptNumber: state.nextReceiptNumber + 1,
    },
  };
}

export function applyReceiptTransaction(
  state: MockTradeState,
  params: {
    customerId: string;
    currency: Currency;
    amountRaw: string;
  },
): TransactionResult<LedgerEntry> {
  const customer = state.customers.find((c) => c.id === params.customerId);
  if (!customer) {
    return { ok: false, error: 'العميل المحدد غير موجود في دليل العملاء.' };
  }
  const err = validateReceiptAmount(params.amountRaw, params.currency);
  if (err) {
    return { ok: false, error: err };
  }

  const amountMinor = toMinorUnits(Number(params.amountRaw), params.currency);
  const amount = fromMinorUnits(amountMinor, params.currency);
  const recId = `PAY-2026-0${state.nextReceiptNumber}`;

  const updatedCustomers: Customer[] = state.customers.map((c) => {
    if (c.id !== customer.id) return c;
    const nextIqd =
      params.currency === 'IQD'
        ? fromMinorUnits(toMinorUnits(c.iqdBal, 'IQD') - amountMinor, 'IQD')
        : c.iqdBal;
    const nextUsd =
      params.currency === 'USD'
        ? fromMinorUnits(toMinorUnits(c.usdBal, 'USD') - amountMinor, 'USD')
        : c.usdBal;

    const nextRows =
      c.statementCurr === params.currency
        ? [
            ...c.statementRows,
            {
              date: '2026-12-07',
              description: `سند قبض ${recId}`,
              debit: 0,
              credit: amount,
              balance: params.currency === 'USD' ? nextUsd : nextIqd,
            },
          ]
        : c.statementRows;

    return { ...c, iqdBal: nextIqd, usdBal: nextUsd, statementRows: nextRows };
  });

  const partyShort = customer.name.split('—')[0]?.trim() ?? customer.name;
  const partyCity = customer.city.split('—').pop()?.trim() ?? customer.city;

  const entry: LedgerEntry = {
    id: recId,
    partyName: partyShort,
    partyMeta: partyCity,
    initials: partyShort.slice(0, 2),
    currency: params.currency,
    total: amount,
    paidPercent: 100,
    remaining: 0,
    statusLabel: 'سند قبض',
    statusTone: 'ok',
    tags: [params.currency === 'USD' ? 'usd' : 'iqd'],
  };

  return {
    ok: true,
    record: entry,
    state: {
      ...state,
      customers: updatedCustomers,
      ledgerEntries: [entry, ...state.ledgerEntries],
      nextReceiptNumber: state.nextReceiptNumber + 1,
    },
  };
}

export function applyTransferTransaction(
  state: MockTradeState,
  params: { fromWh: WarehouseId; toWh: WarehouseId; productId: string; qtyRaw: string },
): TransactionResult<{ qty: number }> {
  const check = validateTransfer({ ...params, catalog: state.products });
  if (!check.valid) {
    return {
      ok: false,
      error: check.sameWarehouse ? 'لا يمكن اختيار نفس المخزن كمصدر ووجهة.' : check.qtyError,
    };
  }
  const qty = Number(params.qtyRaw);
  const updatedProducts = state.products.map((p) => {
    if (p.id !== params.productId) return p;
    return {
      ...p,
      stockByWarehouse: {
        ...p.stockByWarehouse,
        [params.fromWh]: (p.stockByWarehouse[params.fromWh] ?? 0) - qty,
        [params.toWh]: (p.stockByWarehouse[params.toWh] ?? 0) + qty,
      },
    };
  });
  return { ok: true, record: { qty }, state: { ...state, products: updatedProducts } };
}

export function applyStocktakeApproval(
  state: MockTradeState,
  warehouseId: WarehouseId,
  counts: Readonly<Record<string, string>>,
): TransactionResult<{ updatedCount: number }> {
  if (state.stocktakeApproved) {
    return { ok: false, error: 'تم اعتماد الجرد وترحيل التسويات مسبقاً.' };
  }
  const check = validateStocktakeCounts({ counts, catalog: state.products, warehouseId });
  if (!check.valid) return { ok: false, error: check.error };
  if (!check.hasVariances) {
    return { ok: false, error: 'لا توجد فروقات لترحيلها.' };
  }

  let updatedCount = 0;
  const updatedProducts = state.products.map((p) => {
    const nextQty = check.parsedCounts[p.id];
    if (nextQty === undefined) return p;
    updatedCount += 1;
    return {
      ...p,
      stockByWarehouse: {
        ...p.stockByWarehouse,
        [warehouseId]: nextQty,
      },
    };
  });

  return {
    ok: true,
    record: { updatedCount },
    state: { ...state, products: updatedProducts, stocktakeApproved: true },
  };
}

export function applyAddProduct(
  state: MockTradeState,
  params: { name: string; sku: string; barcode: string; priceRaw: string; uom: string },
): TransactionResult<Product> {
  const check = validateNewProduct({ ...params, catalog: state.products });
  if (check.error) return { ok: false, error: check.error };
  const iqdPrice = roundMoney(Number(params.priceRaw), 'IQD');
  const usdPrice = roundMoney(iqdPrice / 1310, 'USD');
  const prod: Product = {
    id: `prod-${state.products.length + 1}`,
    sku: params.sku.trim(),
    barcode: params.barcode.trim(),
    name: params.name.trim(),
    uom: params.uom.trim() || 'كرتون',
    iqdPrice,
    usdPrice,
    iqdCost: roundMoney(iqdPrice * 0.85, 'IQD'),
    usdCost: roundMoney(usdPrice * 0.85, 'USD'),
    stockByWarehouse: { 'wh-1': 20, 'wh-2': 0, 'wh-3': 0 },
  };
  return { ok: true, record: prod, state: { ...state, products: [...state.products, prod] } };
}

export function applyAddCustomer(
  state: MockTradeState,
  params: { name: string; iqdLimitRaw: string; usdLimitRaw: string },
): TransactionResult<Customer> {
  const check = validateNewCustomer(params);
  if (check.error) return { ok: false, error: check.error };
  const cust: Customer = {
    id: `cust-${state.customers.length + 1}`,
    name: params.name.trim(),
    city: 'بغداد',
    iqdBal: 0,
    iqdLimit: roundMoney(Number(params.iqdLimitRaw), 'IQD'),
    usdBal: 0,
    usdLimit: roundMoney(Number(params.usdLimitRaw), 'USD'),
    statementCurr: 'IQD',
    statementRows: [{ date: '2026-12-07', description: 'رصيد افتتاحي', debit: 0, credit: 0, balance: 0 }],
  };
  return { ok: true, record: cust, state: { ...state, customers: [...state.customers, cust] } };
}

export function applyAddSupplier(
  state: MockTradeState,
  params: { name: string; contact: string },
): TransactionResult<Supplier> {
  const err = validateNewSupplier(params.name);
  if (err) return { ok: false, error: err };
  const sup: Supplier = {
    id: `sup-${state.suppliers.length + 1}`,
    name: params.name.trim(),
    contact: params.contact.trim() || 'بغداد',
    iqdPayable: 0,
    usdPayable: 0,
  };
  return { ok: true, record: sup, state: { ...state, suppliers: [...state.suppliers, sup] } };
}

export function computeReceivablesTotals(customers: ReadonlyArray<Customer>): {
  iqd: number;
  usd: number;
  overLimitCount: number;
} {
  let iqdMinor = 0;
  let usdMinor = 0;
  let overLimitCount = 0;
  for (const c of customers) {
    const cIqd = toMinorUnits(c.iqdBal, 'IQD');
    const cUsd = toMinorUnits(c.usdBal, 'USD');
    if (cIqd > 0) iqdMinor += cIqd;
    if (cUsd > 0) usdMinor += cUsd;
    if (
      cIqd > toMinorUnits(c.iqdLimit, 'IQD') ||
      cUsd > toMinorUnits(c.usdLimit, 'USD')
    ) {
      overLimitCount += 1;
    }
  }
  return {
    iqd: fromMinorUnits(iqdMinor, 'IQD'),
    usd: fromMinorUnits(usdMinor, 'USD'),
    overLimitCount,
  };
}

export function computeWarehouseDistribution(
  products: ReadonlyArray<Product>,
): WarehouseStockSummary[] {
  const raw = WAREHOUSES.map((wh) => {
    const catalogQty = products.reduce((sum, p) => sum + (p.stockByWarehouse[wh.id] ?? 0), 0);
    return {
      id: wh.id,
      name: wh.name,
      cartons: wh.baseOtherCartons + catalogQty,
      tone: wh.tone,
    };
  });
  const total = raw.reduce((sum, w) => sum + w.cartons, 0);
  return raw.map((w) => ({
    ...w,
    percent: total > 0 ? Math.round((w.cartons / total) * 100) : 0,
  }));
}

export function computeWarehouseValuation(
  products: ReadonlyArray<Product>,
): WarehouseValuationRow[] {
  return WAREHOUSES.map((wh) => {
    let iqdMinor = 0;
    let usdMinor = 0;
    for (const p of products) {
      const qty = p.stockByWarehouse[wh.id] ?? 0;
      iqdMinor += multiplyLineMinor(qty, p.iqdCost, 'IQD');
      usdMinor += multiplyLineMinor(qty, p.usdCost, 'USD');
    }
    return {
      id: wh.id,
      name: wh.name,
      iqdValue: fromMinorUnits(iqdMinor, 'IQD'),
      usdValue: fromMinorUnits(usdMinor, 'USD'),
    };
  });
}
