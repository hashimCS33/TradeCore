import { normalizeNumericInput, parseNormalizedNumber } from '@/lib/digits';
import { formatMoney } from '@/lib/format';
import {
  fromMinorUnits,
  hasExcessPrecision,
  hasExcessRatePrecision,
  multiplyLineMinor,
  toMinorUnits,
} from '@/lib/money';
import type {
  Currency,
  Customer,
  LedgerEntry,
  LedgerFilterTab,
  Product,
  PurchaseEvaluation,
  PurchaseLineInput,
  SalesInvoiceEvaluation,
  SalesInvoiceLineInput,
  Supplier,
  WarehouseId,
} from '@/types/trade';

function getProductStock(product: Product, warehouseId: string): number {
  return product.stockByWarehouse[warehouseId] ?? 0;
}

function resolveValidWarehouseIds(
  validWarehouseIds: ReadonlySet<string> | undefined,
  catalog: ReadonlyArray<Product>,
): Set<string> {
  if (validWarehouseIds && validWarehouseIds.size > 0) {
    return new Set(validWarehouseIds);
  }
  return new Set(catalog.flatMap((p) => Object.keys(p.stockByWarehouse)));
}

export function lookupBarcode(catalog: ReadonlyArray<Product>, rawCode: string): Product | null {
  const code = normalizeNumericInput(rawCode);
  if (!code) return null;
  return catalog.find((p) => p.barcode === code) ?? null;
}

export function evaluateSalesInvoice(params: {
  lines: ReadonlyArray<SalesInvoiceLineInput>;
  catalog: ReadonlyArray<Product>;
  customer: Customer | undefined;
  warehouseId: WarehouseId | string;
  currency: Currency;
  paidRaw: string;
  overrideApproved: boolean;
  validWarehouseIds?: ReadonlySet<string>;
}): SalesInvoiceEvaluation {
  const { lines, catalog, customer, warehouseId, currency, paidRaw, overrideApproved, validWarehouseIds } = params;

  let totalMinor = 0;
  let totalCostMinor = 0;
  let linesError = '';
  const lineSubtotals: number[] = [];
  const qtyByProduct: Record<string, number> = {};

  const allowedWarehouses = resolveValidWarehouseIds(validWarehouseIds, catalog);
  const validWarehouse = allowedWarehouses.has(warehouseId);
  if (!validWarehouse) {
    linesError = `المخزن المحدد غير صالح (${warehouseId || 'فارغ'}).`;
  }

  if (lines.length === 0 && !linesError) {
    linesError = 'يجب إضافة صنف واحد على الأقل للفاتورة.';
  }

  lines.forEach((line, index) => {
    const product = catalog.find((p) => p.id === line.productId);
    if (!product) {
      lineSubtotals.push(0);
      if (!linesError) {
        linesError = `الصنف في السطر رقم ${index + 1} غير موجود في دليل الأصناف (${line.productId || 'فارغ'}).`;
      }
      return;
    }

    const qty = parseNormalizedNumber(line.qty);
    const unitPrice = currency === 'USD' ? product.usdPrice : product.iqdPrice;
    const unitCost = currency === 'USD' ? product.usdCost : product.iqdCost;
    const validQty = Number.isFinite(qty) && qty > 0 && Number.isInteger(qty);
    const lineSubMinor = validQty ? multiplyLineMinor(qty, unitPrice, currency) : 0;
    lineSubtotals.push(fromMinorUnits(lineSubMinor, currency));

    if (!validQty) {
      if (!linesError) {
        linesError = `كمية الصنف رقم ${index + 1} يجب أن تكون عدداً صحيحاً أكبر من صفر.`;
      }
      return;
    }

    if (!validWarehouse) return;

    const whStock = getProductStock(product, warehouseId as WarehouseId);
    const accumulated = (qtyByProduct[product.id] ?? 0) + qty;
    qtyByProduct[product.id] = accumulated;

    if (qty > whStock) {
      if (!linesError) {
        linesError = `كمية «${product.name}» تتجاوز الرصيد المتوفر في المخزن المحدد (${whStock}).`;
      }
    } else if (accumulated > whStock) {
      if (!linesError) {
        linesError = `إجمالي كمية «${product.name}» في السطور (${accumulated}) يتجاوز الرصيد المتوفر في المخزن المحدد (${whStock}).`;
      }
    } else {
      totalMinor += lineSubMinor;
      totalCostMinor += multiplyLineMinor(qty, unitCost, currency);
    }
  });

  const total = fromMinorUnits(totalMinor, currency);
  const totalCost = fromMinorUnits(totalCostMinor, currency);

  const paidNorm = normalizeNumericInput(paidRaw);
  const paidVal = paidNorm === '' ? NaN : Number(paidNorm);
  let paidError = '';
  if (paidNorm === '' || !Number.isFinite(paidVal)) {
    paidError = 'يرجى إدخال المبلغ المدفوع (صفر أو أكثر).';
  } else if (paidVal < 0) {
    paidError = 'المبلغ المدفوع لا يمكن أن يكون سالباً.';
  } else if (hasExcessPrecision(paidNorm, currency)) {
    paidError =
      currency === 'IQD'
        ? 'الدينار العراقي يقبل أعداداً صحيحة فقط (بدون كسور).'
        : 'الدولار الأمريكي يقبل منزلتين عشريتين كحد أقصى.';
  } else {
    const paidMinor = toMinorUnits(paidVal, currency);
    if (paidMinor > totalMinor) {
      paidError = `المبلغ المدفوع لا يمكن أن يتجاوز إجمالي الفاتورة (${formatMoney(total, currency)}).`;
    }
  }

  const effectivePaidMinor = paidError ? 0 : toMinorUnits(paidVal, currency);
  const remainingMinor = Math.max(0, totalMinor - effectivePaidMinor);
  const remaining = fromMinorUnits(remainingMinor, currency);
  const marginPct =
    totalMinor > 0 ? (((totalMinor - totalCostMinor) / totalMinor) * 100).toFixed(1) : '0.0';

  if (!customer && !linesError) {
    linesError = 'العميل المحدد غير موجود في دليل العملاء.';
  }

  const currentBalMinor = customer
    ? toMinorUnits(currency === 'USD' ? customer.usdBal : customer.iqdBal, currency)
    : 0;
  const creditLimitMinor = customer
    ? toMinorUnits(currency === 'USD' ? customer.usdLimit : customer.iqdLimit, currency)
    : 0;
  const projectedBalanceMinor = currentBalMinor + remainingMinor;
  const projectedBalance = fromMinorUnits(projectedBalanceMinor, currency);
  const creditLimit = fromMinorUnits(creditLimitMinor, currency);
  const overLimit = Boolean(customer) && remainingMinor > 0 && projectedBalanceMinor > creditLimitMinor;

  const creditError =
    overLimit && !overrideApproved
      ? 'لا يمكن ترحيل الفاتورة الآجلة مع تجاوز سقف الائتمان بدون تفعيل اعتماد المالك.'
      : '';

  return {
    total,
    totalCost,
    remaining,
    marginPct,
    lineSubtotals,
    linesError,
    paidError,
    overLimit,
    projectedBalance,
    creditLimit,
    creditError,
    canSubmit: Boolean(customer) && !linesError && !paidError && !creditError && totalMinor > 0,
  };
}

export function evaluatePurchaseInvoice(params: {
  lines: ReadonlyArray<PurchaseLineInput>;
  catalog: ReadonlyArray<Product>;
  supplier: Supplier | undefined;
  warehouseId: WarehouseId | string;
  currency: Currency;
  paidRaw: string;
  validWarehouseIds?: ReadonlySet<string>;
}): PurchaseEvaluation {
  const { lines, catalog, supplier, warehouseId, currency, paidRaw, validWarehouseIds } = params;
  let totalMinor = 0;
  let error = '';
  const lineSubtotals: number[] = [];
  const lineErrors: Array<{ qty: boolean; cost: boolean }> = [];

  const allowedWarehouses = resolveValidWarehouseIds(validWarehouseIds, catalog);
  if (!supplier) {
    error = 'المورد المحدد غير موجود في دليل الموردين.';
  } else if (!allowedWarehouses.has(warehouseId)) {
    error = 'المخزن المستلم غير صالح.';
  } else if (lines.length === 0) {
    error = 'يجب إضافة صنف واحد على الأقل لفاتورة الشراء.';
  }

  lines.forEach((line, idx) => {
    const product = catalog.find((p) => p.id === line.productId);
    const qty = parseNormalizedNumber(line.qty);
    const costStr = normalizeNumericInput(String(line.unitCost ?? ''));
    const cost = costStr === '' ? NaN : Number(costStr);

    const badQty = !Number.isFinite(qty) || qty <= 0 || !Number.isInteger(qty);
    const badCost =
      costStr === '' ||
      !Number.isFinite(cost) ||
      cost <= 0 ||
      hasExcessPrecision(costStr, currency);

    lineErrors.push({ qty: badQty, cost: badCost });

    if (!product) {
      lineSubtotals.push(0);
      if (!error) error = `الصنف في السطر رقم ${idx + 1} غير موجود في دليل الأصناف.`;
      return;
    }

    const subMinor = !badQty && !badCost ? multiplyLineMinor(qty, cost, currency) : 0;
    lineSubtotals.push(fromMinorUnits(subMinor, currency));
    if (badQty && !error) error = `كمية الصنف رقم ${idx + 1} يجب أن تكون عدداً صحيحاً أكبر من صفر.`;
    else if (badCost && !error)
      error = `تكلفة الوحدة للصنف رقم ${idx + 1} غير صالحة أو تتجاوز الدقة المسموحة.`;
    totalMinor += subMinor;
  });

  const paidNorm = normalizeNumericInput(paidRaw);
  const paidVal = paidNorm === '' ? NaN : Number(paidNorm);
  let paidInvalid = false;
  if (paidNorm === '' || !Number.isFinite(paidVal) || paidVal < 0) {
    paidInvalid = true;
    if (!error) error = 'المبلغ المدفوع للمورد لا يمكن أن يكون سالباً.';
  } else if (hasExcessPrecision(paidNorm, currency)) {
    paidInvalid = true;
    if (!error) {
      error =
        currency === 'IQD'
          ? 'الدينار العراقي يقبل أعداداً صحيحة فقط.'
          : 'الدولار الأمريكي يقبل منزلتين عشريتين كحد أقصى.';
    }
  } else {
    const paidMinor = toMinorUnits(paidVal, currency);
    if (!error && paidMinor > totalMinor) {
      paidInvalid = true;
      error = 'المبلغ المدفوع لا يمكن أن يتجاوز إجمالي فاتورة الشراء.';
    }
  }

  const total = fromMinorUnits(totalMinor, currency);
  const effPaidMinor = paidInvalid ? 0 : toMinorUnits(paidVal, currency);
  const remaining = fromMinorUnits(Math.max(0, totalMinor - effPaidMinor), currency);

  return {
    total,
    remaining,
    lineSubtotals,
    lineErrors,
    error,
    paidInvalid,
    canSubmit: !error && !paidInvalid && totalMinor > 0,
  };
}

export function validateReceiptAmount(raw: string, currency: Currency = 'IQD'): string {
  const norm = normalizeNumericInput(raw);
  const value = norm === '' ? NaN : Number(norm);
  if (norm === '' || !Number.isFinite(value) || value <= 0) {
    return 'المبلغ المستلم يجب أن يكون أكبر من صفر (لا يقبل القيم السالبة).';
  }
  if (hasExcessPrecision(norm, currency)) {
    return currency === 'IQD'
      ? 'الدينار العراقي يقبل أعداداً صحيحة فقط (بدون كسور).'
      : 'الدولار الأمريكي يقبل منزلتين عشريتين كحد أقصى.';
  }
  return '';
}

export function validateSupplierPayment(raw: string, currency: Currency = 'IQD'): string {
  const norm = normalizeNumericInput(raw);
  const value = norm === '' ? NaN : Number(norm);
  if (norm === '' || !Number.isFinite(value) || value <= 0) {
    return 'المبلغ المدفوع للمورد يجب أن يكون أكبر من صفر.';
  }
  if (hasExcessPrecision(norm, currency)) {
    return currency === 'IQD'
      ? 'الدينار العراقي يقبل أعداداً صحيحة فقط (بدون كسور).'
      : 'الدولار الأمريكي يقبل منزلتين عشريتين كحد أقصى.';
  }
  return '';
}

export function validateTransfer(params: {
  fromWh: WarehouseId | string;
  toWh: WarehouseId | string;
  productId: string;
  qtyRaw: string;
  catalog: ReadonlyArray<Product>;
  validWarehouseIds?: ReadonlySet<string>;
}): { sameWarehouse: boolean; qtyError: string; valid: boolean } {
  const { fromWh, toWh, productId, qtyRaw, catalog, validWarehouseIds } = params;
  const sameWarehouse = fromWh === toWh;
  const allowedWarehouses = resolveValidWarehouseIds(validWarehouseIds, catalog);
  if (!allowedWarehouses.has(fromWh) || !allowedWarehouses.has(toWh)) {
    return { sameWarehouse, qtyError: 'المخزن المصدر أو الوجهة غير صالح.', valid: false };
  }
  const product = catalog.find((p) => p.id === productId);
  if (!product) {
    return { sameWarehouse, qtyError: 'الصنف المحدد غير موجود في دليل الأصناف.', valid: false };
  }
  const maxStock = getProductStock(product, fromWh as WarehouseId);
  const qtyNorm = normalizeNumericInput(qtyRaw);
  const qty = qtyNorm === '' ? NaN : Number(qtyNorm);
  let qtyError = '';
  if (qtyNorm === '' || !Number.isFinite(qty) || qty <= 0 || !Number.isInteger(qty)) {
    qtyError = 'كمية النقل يجب أن تكون عدداً صحيحاً أكبر من صفر (لا تقبل القيم السالبة أو الصفر).';
  } else if (qty > maxStock) {
    qtyError = `كمية النقل تتجاوز الرصيد المتوفر في المخزن المصدر (${maxStock}).`;
  }
  return { sameWarehouse, qtyError, valid: !sameWarehouse && !qtyError };
}

export function validateStocktakeCounts(params: {
  counts: Readonly<Record<string, string>>;
  catalog: ReadonlyArray<Product>;
  warehouseId: WarehouseId;
}): {
  valid: boolean;
  error: string;
  variances: Record<string, number>;
  hasVariances: boolean;
  parsedCounts: Record<string, number>;
} {
  const { counts, catalog, warehouseId } = params;
  const variances: Record<string, number> = {};
  const parsedCounts: Record<string, number> = {};
  let hasVariances = false;

  for (const prod of catalog) {
    const raw = counts[prod.id];
    if (raw === undefined) continue;
    const norm = normalizeNumericInput(raw);
    const val = norm === '' ? NaN : Number(norm);
    if (norm === '' || !Number.isFinite(val) || val < 0 || !Number.isInteger(val)) {
      return {
        valid: false,
        error: 'العدّ الفعلي يجب أن يكون عدداً صحيحاً (صفر أو أكثر، لا يقبل القيم السالبة).',
        variances: {},
        hasVariances: false,
        parsedCounts: {},
      };
    }
    const book = getProductStock(prod, warehouseId);
    const diff = val - book;
    variances[prod.id] = diff;
    parsedCounts[prod.id] = val;
    if (diff !== 0) hasVariances = true;
  }

  return { valid: true, error: '', variances, hasVariances, parsedCounts };
}

export function validateExchangeRate(raw: string, requiredCrossCurrency: boolean): string {
  if (!requiredCrossCurrency) return '';
  const trimmed = normalizeNumericInput(raw);
  const value = trimmed === '' ? NaN : Number(trimmed);
  if (trimmed === '' || !Number.isFinite(value) || value <= 0) {
    return 'سعر الصرف (د.ع مقابل 1 دولار) مطلوب ويجب أن يكون أكبر من صفر.';
  }
  if (value === 1) {
    return 'يرجى إدخال سعر صرف فعلي مختلف عن 1 عند اختلاف عملة الفاتورة عن عملة تكلفة الصنف.';
  }
  if (hasExcessRatePrecision(trimmed)) {
    return 'سعر الصرف يقبل 4 منازل عشرية كحد أقصى.';
  }
  return '';
}

export function validateNewProduct(params: {
  name: string;
  sku: string;
  barcode: string;
  priceRaw: string;
  usdPriceRaw?: string;
  excludeProductId?: string;
  catalog: ReadonlyArray<Product>;
}): { field: 'name' | 'sku' | 'barcode' | 'price' | 'usdPrice' | null; error: string } {
  const name = params.name.trim();
  const sku = params.sku.trim();
  const barcode = normalizeNumericInput(params.barcode);
  const priceNorm = normalizeNumericInput(params.priceRaw);
  const price = priceNorm === '' ? NaN : Number(priceNorm);

  if (!name) return { field: 'name', error: 'يرجى إدخال اسم الصنف.' };
  if (!sku) return { field: 'sku', error: 'يرجى إدخال رمز الصنف (SKU).' };
  if (
    barcode &&
    params.catalog.some((p) => p.barcode === barcode && p.id !== params.excludeProductId)
  ) {
    return { field: 'barcode', error: `الباركود (${barcode}) مستخدم مسبقاً لصنف آخر في الشركة.` };
  }
  if (
    priceNorm === '' ||
    !Number.isFinite(price) ||
    price <= 0 ||
    hasExcessPrecision(priceNorm, 'IQD')
  ) {
    return { field: 'price', error: 'سعر البيع يجب أن يكون عدداً صحيحاً أكبر من صفر.' };
  }
  if (params.usdPriceRaw !== undefined) {
    const usdTrim = normalizeNumericInput(params.usdPriceRaw);
    const usd = usdTrim === '' ? NaN : Number(usdTrim);
    if (usdTrim === '' || !Number.isFinite(usd) || usd < 0 || hasExcessPrecision(usdTrim, 'USD')) {
      return {
        field: 'usdPrice',
        error: 'سعر البيع ($) يجب أن يكون صفراً أو أكثر وبحد أقصى منزلتين عشريتين.',
      };
    }
  }
  return { field: null, error: '' };
}

export function validateNewCustomer(params: {
  name: string;
  iqdLimitRaw: string;
  usdLimitRaw: string;
}): { field: 'name' | 'iqdLimit' | 'usdLimit' | null; error: string } {
  if (!params.name.trim()) return { field: 'name', error: 'يرجى إدخال اسم العميل أو المحل.' };
  const iqdNorm = normalizeNumericInput(params.iqdLimitRaw);
  const usdNorm = normalizeNumericInput(params.usdLimitRaw);
  const iqd = iqdNorm === '' ? NaN : Number(iqdNorm);
  const usd = usdNorm === '' ? NaN : Number(usdNorm);
  if (
    iqdNorm === '' ||
    !Number.isFinite(iqd) ||
    iqd < 0 ||
    hasExcessPrecision(iqdNorm, 'IQD')
  ) {
    return { field: 'iqdLimit', error: 'سقف الائتمان (د.ع) يجب أن يكون صفراً أو أكثر بدون كسور.' };
  }
  if (
    usdNorm === '' ||
    !Number.isFinite(usd) ||
    usd < 0 ||
    hasExcessPrecision(usdNorm, 'USD')
  ) {
    return { field: 'usdLimit', error: 'سقف الائتمان ($) لا يمكن أن يكون سالباً.' };
  }
  return { field: null, error: '' };
}

export function validateNewSupplier(name: string): string {
  return name.trim() ? '' : 'يرجى إدخال اسم المورد أو الشركة.';
}

export function filterLedgerEntries(
  entries: ReadonlyArray<LedgerEntry>,
  tab: LedgerFilterTab,
  query: string,
): LedgerEntry[] {
  const normalized = query.trim().toLowerCase();
  return entries.filter((entry) => {
    const matchesTab = tab === 'all' || entry.tags.includes(tab);
    if (!matchesTab) return false;
    if (!normalized) return true;
    const haystack = `${entry.id} ${entry.partyName} ${entry.partyMeta} ${entry.statusLabel}`.toLowerCase();
    return haystack.includes(normalized);
  });
}

/** Prefill for a purchase line: the recorded cost in that currency, otherwise empty so the user must enter it. */
export function defaultUnitCost(product: Product | undefined, currency: Currency): string {
  const cost = (currency === 'USD' ? product?.usdCost : product?.iqdCost) ?? 0;
  return cost > 0 ? String(cost) : '';
}

/** Physical quantities going back to the supplier. Blank or zero means the product stays in stock. */
export function evaluateReturnedLines(params: {
  lines: ReadonlyArray<{ productId: string; quantity: number }>;
  rawQtys: Readonly<Record<string, string>>;
  available: Readonly<Record<string, number>>;
}): { returnedLines: Array<{ productId: string; returnedQuantity: number }>; error: string } {
  const returnedLines: Array<{ productId: string; returnedQuantity: number }> = [];
  for (const line of params.lines) {
    const raw = normalizeNumericInput(params.rawQtys[line.productId] ?? '');
    if (raw === '') continue;
    const qty = Number(raw);
    let error = '';
    if (!Number.isFinite(qty) || qty < 0 || !/^\d*(\.\d{0,3})?$/.test(raw)) {
      error = 'كمية المرتجع يجب أن تكون صفراً أو أكثر وبحد أقصى 3 منازل عشرية.';
    } else if (qty > line.quantity) {
      error = `كمية المرتجع تتجاوز الكمية المشتراة في الفاتورة (${line.quantity}).`;
    } else if (qty > (params.available[line.productId] ?? 0)) {
      error = `كمية المرتجع تتجاوز الرصيد المتوفر في مخزن الفاتورة (${params.available[line.productId] ?? 0}).`;
    }
    if (error) return { returnedLines: [], error };
    if (qty > 0) returnedLines.push({ productId: line.productId, returnedQuantity: qty });
  }
  return { returnedLines, error: '' };
}
