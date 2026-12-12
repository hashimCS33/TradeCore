import type {
  Currency,
  Customer,
  LedgerEntry,
  Product,
  PurchaseInvoiceRecord,
  SalesInvoiceRecord,
  Supplier,
  Warehouse,
  WarehouseId,
  WeeklySalesSeries,
} from '@/types/trade';

export const COMPANY_NAME = 'شركة الرافدين لتجارة الجملة';
export const ACTIVE_WAREHOUSE = 'مخزن جميلة المركزي';

export const WAREHOUSES: ReadonlyArray<Warehouse> = [
  { id: 'wh-1', name: 'مخزن جميلة المركزي', baseOtherCartons: 2759, tone: 'primary' },
  { id: 'wh-2', name: 'مخزن الكرادة — التوزيع', baseOtherCartons: 1222, tone: 'ok' },
  { id: 'wh-3', name: 'مخزن عويريج — الاحتياطي', baseOtherCartons: 652, tone: 'warn' },
];

export const VALID_WAREHOUSE_IDS: ReadonlySet<string> = new Set(WAREHOUSES.map((w) => w.id));

export const WEEK_DAYS = [
  'السبت',
  'الأحد',
  'الاثنين',
  'الثلاثاء',
  'الأربعاء',
  'الخميس',
  'الجمعة',
] as const;

export const INITIAL_PRODUCTS: ReadonlyArray<Product> = [
  {
    id: 'oil',
    sku: 'OIL-1L-24',
    barcode: '6281001000241',
    name: 'زيت طبخ نباتي 1 لتر (كرتون 24 قطعة)',
    uom: 'كرتون (24 قطعة)',
    iqdPrice: 84000,
    usdPrice: 64.0,
    iqdCost: 71500,
    usdCost: 54.5,
    stockByWarehouse: { 'wh-1': 59, 'wh-2': 12, 'wh-3': 8 },
  },
  {
    id: 'sug',
    sku: 'SUG-50KG',
    barcode: '6281002000508',
    name: 'سكر أبيض مستورد 50 كغم (كيس)',
    uom: 'كيس (50 كغم)',
    iqdPrice: 50000,
    usdPrice: 38.5,
    iqdCost: 43000,
    usdCost: 33.0,
    stockByWarehouse: { 'wh-1': 40, 'wh-2': 6, 'wh-3': 15 },
  },
  {
    id: 'tea',
    sku: 'TEA-12-BX',
    barcode: '6281003000127',
    name: 'شاي سيلاني فاخر (كرتون 12 علبة)',
    uom: 'كرتون (12 علبة)',
    iqdPrice: 120000,
    usdPrice: 92.0,
    iqdCost: 102000,
    usdCost: 78.0,
    stockByWarehouse: { 'wh-1': 32, 'wh-2': 10, 'wh-3': 5 },
  },
];

export const INITIAL_CUSTOMERS: ReadonlyArray<Customer> = [
  {
    id: 'cust-1',
    name: 'سوبرماركت النخيل — الكرادة',
    city: 'بغداد — الكرادة',
    iqdBal: 5600000,
    iqdLimit: 5000000,
    usdBal: 0,
    usdLimit: 3000,
    statementCurr: 'IQD',
    statementRows: [
      { date: '2026-12-01', description: 'رصيد افتتاحي', debit: 3600000, credit: 0, balance: 3600000 },
      { date: '2026-12-07', description: 'فاتورة بيع INV-2026-0412', debit: 3500000, credit: 0, balance: 7100000 },
      { date: '2026-12-07', description: 'دفعة نقدية مع الفاتورة', debit: 0, credit: 1500000, balance: 5600000 },
    ],
  },
  {
    id: 'cust-2',
    name: 'شركة بابل للمواد الغذائية — النجف',
    city: 'النجف الأشرف',
    iqdBal: 1200000,
    iqdLimit: 5000000,
    usdBal: 3100,
    usdLimit: 5000,
    statementCurr: 'USD',
    statementRows: [
      { date: '2026-12-02', description: 'رصيد افتتاحي', debit: 2000, credit: 0, balance: 2000 },
      { date: '2026-12-06', description: 'فاتورة بيع INV-2026-0410', debit: 2100, credit: 0, balance: 4100 },
      { date: '2026-12-06', description: 'دفعة نقدية', debit: 0, credit: 1000, balance: 3100 },
    ],
  },
  {
    id: 'cust-3',
    name: 'أسواق دجلة — المنصور',
    city: 'بغداد — المنصور',
    iqdBal: 0,
    iqdLimit: 4000000,
    usdBal: 0,
    usdLimit: 4000,
    statementCurr: 'USD',
    statementRows: [
      { date: '2026-12-07', description: 'فاتورة بيع INV-2026-0411', debit: 1440, credit: 0, balance: 1440 },
      { date: '2026-12-07', description: 'تسديد نقدي كامل', debit: 0, credit: 1440, balance: 0 },
    ],
  },
];

export const INITIAL_SUPPLIERS: ReadonlyArray<Supplier> = [
  {
    id: 'sup-1',
    name: 'شركة دجلة للاستيراد',
    contact: 'بغداد — جميلة · 0771-220-1100',
    iqdPayable: 2400000,
    usdPayable: 0,
  },
  {
    id: 'sup-2',
    name: 'شركة الفرات للاستيراد',
    contact: 'البصرة — أم قصر · 0780-550-3300',
    iqdPayable: 0,
    usdPayable: 2200,
  },
];

export const INITIAL_SALES_INVOICES: ReadonlyArray<SalesInvoiceRecord> = [
  {
    id: 'INV-2026-0412',
    customerId: 'cust-1',
    customerName: 'سوبرماركت النخيل — الكرادة',
    warehouseId: 'wh-1',
    warehouseName: 'مخزن جميلة المركزي',
    packSummary: '45 كرتون (1,080 قطعة)',
    currency: 'IQD',
    total: 3500000,
    paid: 1500000,
    remaining: 2000000,
    lines: [
      {
        productId: 'oil',
        name: 'زيت طبخ نباتي 1 لتر (24 قطعة)',
        qty: 45,
        qtyLabel: '45 كرتون',
        unitPrice: 77778,
        subtotal: 3500000,
      },
    ],
  },
  {
    id: 'INV-2026-0411',
    customerId: 'cust-3',
    customerName: 'أسواق دجلة — المنصور',
    warehouseId: 'wh-1',
    warehouseName: 'مخزن جميلة المركزي',
    packSummary: '12 كرتون (144 قطعة)',
    currency: 'USD',
    total: 1440,
    paid: 1440,
    remaining: 0,
    lines: [
      {
        productId: 'tea',
        name: 'شاي سيلاني فاخر (12 علبة)',
        qty: 12,
        qtyLabel: '12 كرتون',
        unitPrice: 120,
        subtotal: 1440,
      },
    ],
  },
];

export const INITIAL_PURCHASES: ReadonlyArray<PurchaseInvoiceRecord> = [
  {
    id: 'PUR-2026-0095',
    supplierId: 'sup-1',
    supplierName: 'شركة دجلة للاستيراد',
    warehouseId: 'wh-1',
    warehouseName: 'مخزن جميلة المركزي',
    currency: 'IQD',
    total: 6400000,
    paid: 4000000,
    remaining: 2400000,
    itemCount: 2,
    status: 'unallocated',
  },
  {
    id: 'PUR-2026-0094',
    supplierId: 'sup-2',
    supplierName: 'شركة الفرات للاستيراد',
    warehouseId: 'wh-2',
    warehouseName: 'مخزن الكرادة — التوزيع',
    currency: 'USD',
    total: 3200,
    paid: 1000,
    remaining: 2200,
    itemCount: 2,
    status: 'partially_sold',
  },
];

export const INITIAL_LEDGER_ENTRIES: ReadonlyArray<LedgerEntry> = [
  {
    id: 'INV-2026-0412',
    partyName: 'سوبرماركت النخيل',
    partyMeta: 'الكرادة',
    initials: 'نخ',
    currency: 'IQD',
    total: 3500000,
    paidPercent: 43,
    remaining: 2000000,
    statusLabel: 'تجاوز الحد',
    statusTone: 'danger',
    tags: ['iqd', 'risk'],
  },
  {
    id: 'INV-2026-0411',
    partyName: 'أسواق دجلة للجملة',
    partyMeta: 'المنصور',
    initials: 'دج',
    currency: 'USD',
    total: 1440,
    paidPercent: 100,
    remaining: 0,
    statusLabel: 'مسدد نقداً',
    statusTone: 'ok',
    tags: ['usd'],
  },
  {
    id: 'PUR-2026-0094',
    partyName: 'شركة الفرات للاستيراد',
    partyMeta: 'مورد',
    initials: 'فر',
    currency: 'USD',
    total: 3200,
    paidPercent: 31,
    remaining: 2200,
    statusLabel: 'ذمة مورد',
    statusTone: 'warn',
    tags: ['usd'],
  },
  {
    id: 'PAY-2026-0189',
    partyName: 'مخازن الزوراء',
    partyMeta: 'البياع',
    initials: 'زو',
    currency: 'IQD',
    total: 2000000,
    paidPercent: 63,
    remaining: 750000,
    statusLabel: 'سند قبض',
    statusTone: 'ok',
    tags: ['iqd'],
  },
];

export const WEEKLY_SALES_SERIES: Record<Currency, WeeklySalesSeries> = {
  IQD: {
    title: 'المبيعات الأسبوعية — مليون دينار عراقي (د.ع)',
    ariaLabel: 'مخطط المبيعات الأسبوعية بالدينار العراقي من السبت إلى الجمعة',
    values: [38, 52, 46, 61, 58, 72, 66],
    labels: ['38م', '52م', '46م', '61م', '58م', '72م', '66م'],
    yTicks: ['90م', '60م', '30م', '0'],
    tone: 'iqd',
  },
  USD: {
    title: 'المبيعات الأسبوعية — ألف دولار أمريكي ($)',
    ariaLabel: 'مخطط المبيعات الأسبوعية بالدولار الأمريكي من السبت إلى الجمعة',
    values: [18, 24, 21, 30, 27, 34, 31],
    labels: ['$18k', '$24k', '$21k', '$30k', '$27k', '$34k', '$31k'],
    yTicks: ['$40k', '$27k', '$13k', '$0'],
    tone: 'usd',
  },
};

export function getProductStock(product: Product, warehouseId: WarehouseId): number {
  return product.stockByWarehouse[warehouseId] ?? 0;
}

export function getWarehouseName(warehouseId: WarehouseId): string {
  return WAREHOUSES.find((w) => w.id === warehouseId)?.name ?? warehouseId;
}
