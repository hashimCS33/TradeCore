export type Currency = 'IQD' | 'USD';

export type WarehouseId = string;

export type LedgerFilterTab = 'all' | 'iqd' | 'usd' | 'risk';

export type UiStateMode = 'normal' | 'loading' | 'empty' | 'error';

export type NavSectionId =
  | 'dashboard'
  | 'sales'
  | 'purchases'
  | 'inventory'
  | 'reports';

export type SalesSubTab = 'new-sale' | 'invoices' | 'customers';
export type PurchasesSubTab = 'new-purchase' | 'invoices' | 'suppliers';

export interface Warehouse {
  id: WarehouseId;
  name: string;
  baseOtherCartons: number;
  tone: 'primary' | 'ok' | 'warn';
}

export interface Product {
  id: string;
  sku: string;
  barcode: string;
  name: string;
  uom: string;
  iqdPrice: number;
  usdPrice: number;
  iqdCost: number;
  usdCost: number;
  costCurrencyCode?: Currency;
  reorderLevel?: number;
  totalStock?: number;
  rowVersion?: string;
  stockByWarehouse: Record<WarehouseId, number>;
  stockVersionsByWarehouse?: Record<WarehouseId, string>;
}

export interface StatementRow {
  date: string;
  description: string;
  debit: number;
  credit: number;
  balance: number;
}

export interface Customer {
  id: string;
  name: string;
  city: string;
  iqdBal: number;
  iqdLimit: number;
  usdBal: number;
  usdLimit: number;
  statementCurr: Currency;
  statementRows: StatementRow[];
}

export interface Supplier {
  id: string;
  name: string;
  contact: string;
  iqdPayable: number;
  usdPayable: number;
}

export interface SalesInvoiceLineSummary {
  productId: string;
  name: string;
  qty: number;
  qtyLabel: string;
  unitPrice: number;
  subtotal: number;
}

export interface SalesInvoiceRecord {
  id: string;
  customerId: string;
  customerName: string;
  warehouseId: WarehouseId;
  warehouseName: string;
  packSummary: string;
  currency: Currency;
  total: number;
  paid: number;
  remaining: number;
  overrideApproved?: boolean;
  returned?: boolean;
  lines: SalesInvoiceLineSummary[];
}

export type PurchaseStatus = 'unallocated' | 'partially_sold' | 'voided' | 'credit_note';

export interface PurchaseLineInput {
  productId: string;
  qty: number | string;
  unitCost: number | string;
}

export interface PurchaseInvoiceRecord {
  id: string;
  invoiceNumber?: string;
  supplierId: string;
  supplierName: string;
  warehouseId: WarehouseId;
  warehouseName: string;
  currency: Currency;
  total: number;
  paid: number;
  remaining: number;
  itemCount: number;
  status: PurchaseStatus;
  /** Invoiced quantity per product, for recording a physical return. */
  lines?: ReadonlyArray<{ productId: string; quantity: number }>;
}

export interface PurchaseEvaluation {
  total: number;
  remaining: number;
  lineSubtotals: number[];
  lineErrors: Array<{ qty: boolean; cost: boolean }>;
  error: string;
  paidInvalid: boolean;
  canSubmit: boolean;
}

export interface LedgerEntry {
  id: string;
  partyName: string;
  partyMeta: string;
  initials: string;
  currency: Currency;
  total: number;
  paidPercent: number;
  remaining: number;
  statusLabel: string;
  statusTone: 'ok' | 'warn' | 'danger';
  tags: ReadonlyArray<'iqd' | 'usd' | 'risk'>;
  overrideApproved?: boolean;
}

export interface WarehouseStockSummary {
  id: WarehouseId;
  name: string;
  cartons: number;
  percent: number;
  tone: 'primary' | 'ok' | 'warn';
}

export interface WarehouseValuationRow {
  id: WarehouseId;
  name: string;
  iqdValue: number;
  usdValue: number;
}

export interface WeeklySalesSeries {
  title: string;
  ariaLabel: string;
  values: ReadonlyArray<number>;
  labels: ReadonlyArray<string>;
  yTicks: ReadonlyArray<string>;
  tone: 'iqd' | 'usd';
}

export interface SalesInvoiceLineInput {
  productId: string;
  qty: number | string;
}

export interface SalesInvoiceEvaluation {
  total: number;
  totalCost: number;
  remaining: number;
  marginPct: string;
  lineSubtotals: number[];
  linesError: string;
  paidError: string;
  overLimit: boolean;
  projectedBalance: number;
  creditLimit: number;
  creditError: string;
  canSubmit: boolean;
}
