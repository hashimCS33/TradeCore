import { apiClient, type AuthUserDto } from '@/lib/apiClient';
import type {
  Currency,
  Customer,
  LedgerEntry,
  Product,
  PurchaseInvoiceRecord,
  PurchaseStatus,
  SalesInvoiceRecord,
  StatementRow,
  Supplier,
  Warehouse,
} from '@/types/trade';

export interface BackendWarehouseDto {
  id: string;
  name: string;
  location: string;
  isActive: boolean;
}

export interface BackendProductDto {
  id: string;
  sku: string;
  barcode: string | null;
  name: string;
  uom: string;
  iqdPrice: number;
  usdPrice: number;
  reorderLevel: number;
  costCurrencyCode: Currency;
  averageUnitCost: number;
  totalStock: number;
  warehouseStock: Record<string, number>;
  warehouseStockVersions?: Record<string, string>;
  rowVersion?: string;
}

export interface BackendCustomerDto {
  id: string;
  name: string;
  city: string;
  iqdCreditLimit: number;
  usdCreditLimit: number;
  balanceIqd: number;
  balanceUsd: number;
  isActive: boolean;
}

export interface BackendSupplierDto {
  id: string;
  name: string;
  contact: string;
  balanceIqd: number;
  balanceUsd: number;
  isActive: boolean;
}

export interface BackendSalesInvoiceSummaryDto {
  id: string;
  invoiceNumber: string;
  customerId: string;
  warehouseId: string;
  currencyCode: Currency;
  totalAmount: number;
  paidAmount: number;
  remainingAmount: number;
  isReturned: boolean;
  creditOverrideApproved: boolean;
  createdAtUtc: string;
}

export interface BackendPurchaseSummaryDto {
  id: string;
  invoiceNumber: string;
  supplierId: string;
  warehouseId: string;
  currencyCode: Currency;
  totalAmount: number;
  paidAmount: number;
  remainingAmount: number;
  status: 'Unallocated' | 'PartiallySold' | 'Voided' | 'CreditNoteIssued';
  createdAtUtc: string;
  itemCount?: number;
  lines?: Array<{ productId: string; quantity: number }>;
}

export interface DailySalesTotal {
  date: string;
  totalIqd: number;
  totalUsd: number;
}

export interface BackendDashboardSummaryDto {
  totalSalesIqd: number;
  totalSalesUsd: number;
  totalReceivablesIqd: number;
  totalReceivablesUsd: number;
  totalPayablesIqd: number;
  totalPayablesUsd: number;
  lowStockCount: number;
  productCount: number;
  warehouseCount: number;
  weeklySales?: DailySalesTotal[];
}

export interface BackendOperationalReportsDto {
  warehouseValuations: Array<{
    warehouseId: string;
    warehouseName: string;
    totalQuantity: number;
    valuationIqd: number;
    valuationUsd: number;
  }>;
  customerAgingIqd: Array<{
    customerId: string;
    customerName: string;
    currencyCode: Currency;
    current0To30: number;
    days31To60: number;
    days60Plus: number;
    totalDebt: number;
  }>;
  customerAgingUsd: Array<{
    customerId: string;
    customerName: string;
    currencyCode: Currency;
    current0To30: number;
    days31To60: number;
    days60Plus: number;
    totalDebt: number;
  }>;
  supplierPayables: Array<{
    supplierId: string;
    supplierName: string;
    payableIqd: number;
    payableUsd: number;
  }>;
  salesProfitIqd: {
    currencyCode: Currency;
    invoiceCount: number;
    grossSales: number;
    returnsTotal: number;
    netSales: number;
    estimatedCogs: number;
    estimatedGrossProfit: number;
  };
  salesProfitUsd: {
    currencyCode: Currency;
    invoiceCount: number;
    grossSales: number;
    returnsTotal: number;
    netSales: number;
    estimatedCogs: number;
    estimatedGrossProfit: number;
  };
  generatedAtUtc: string;
  salesProfitPeriod?: 'all' | 'daily' | 'monthly';
  salesProfitReferenceDate?: string | null;
}

export type SalesProfitPeriod = 'all' | 'daily' | 'monthly';

export async function fetchOperationalReports(
  salesPeriod: SalesProfitPeriod = 'all',
  referenceDate?: string,
): Promise<BackendOperationalReportsDto> {
  const params = new URLSearchParams();
  if (salesPeriod !== 'all') {
    params.set('salesPeriod', salesPeriod);
    if (referenceDate) params.set('date', referenceDate);
  }
  const qs = params.toString();
  return apiClient.request<BackendOperationalReportsDto>(
    qs ? `/reports/operational?${qs}` : '/reports/operational',
  );
}

export interface BackendStocktakeSessionDto {
  id: string;
  warehouseId: string;
  status: 'PendingReview' | 'Approved';
  createdAtUtc: string;
  approvedAtUtc: string | null;
}

export interface PagedResponseDto<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface PaginationMeta {
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface LiveWorkspaceSnapshot {
  user: AuthUserDto;
  warehouses: Warehouse[];
  products: Product[];
  customers: Customer[];
  suppliers: Supplier[];
  salesInvoices: SalesInvoiceRecord[];
  salesPagination: PaginationMeta;
  purchases: PurchaseInvoiceRecord[];
  purchasesPagination: PaginationMeta;
  ledgerEntries: LedgerEntry[];
  dashboard: BackendDashboardSummaryDto;
  reports: BackendOperationalReportsDto;
}

const WAREHOUSE_TONES: Array<'primary' | 'ok' | 'warn'> = ['primary', 'ok', 'warn'];

function mapPurchaseStatus(status: BackendPurchaseSummaryDto['status']): PurchaseStatus {
  switch (status) {
    case 'Unallocated':
      return 'unallocated';
    case 'PartiallySold':
      return 'partially_sold';
    case 'Voided':
      return 'voided';
    case 'CreditNoteIssued':
      return 'credit_note';
  }
}

export async function fetchWorkspaceSnapshot(
  user: AuthUserDto,
  salesPage = 1,
  purchasesPage = 1,
  pageSize = 50,
  reportFilter: { period: SalesProfitPeriod; referenceDate?: string } = { period: 'all' },
): Promise<LiveWorkspaceSnapshot> {
  const [whDtos, prodDtos, custDtos, supDtos, salePaged, purPaged, dashboard, reports] =
    await Promise.all([
      apiClient.request<BackendWarehouseDto[]>('/warehouses'),
      apiClient.request<BackendProductDto[]>('/products'),
      apiClient.request<BackendCustomerDto[]>('/customers'),
      apiClient.request<BackendSupplierDto[]>('/suppliers'),
      apiClient.request<PagedResponseDto<BackendSalesInvoiceSummaryDto>>(
        `/sales-invoices?page=${salesPage}&pageSize=${pageSize}`,
      ),
      apiClient.request<PagedResponseDto<BackendPurchaseSummaryDto>>(
        `/purchase-invoices?page=${purchasesPage}&pageSize=${pageSize}`,
      ),
      apiClient.request<BackendDashboardSummaryDto>('/dashboard'),
      fetchOperationalReports(reportFilter.period, reportFilter.referenceDate),
    ]);

  const saleDtos = salePaged.items;
  const purDtos = purPaged.items;

  const warehouses: Warehouse[] = whDtos.map((w, i) => ({
    id: w.id,
    name: w.name,
    baseOtherCartons: 0,
    tone: WAREHOUSE_TONES[i % WAREHOUSE_TONES.length] ?? 'primary',
  }));
  const whNameById = new Map(warehouses.map((w) => [w.id, w.name]));

  const products: Product[] = prodDtos.map((p) => {
    const stockByWarehouse: Record<string, number> = {};
    for (const w of warehouses) {
      stockByWarehouse[w.id] = p.warehouseStock[w.id] ?? 0;
    }
    for (const [k, v] of Object.entries(p.warehouseStock)) {
      stockByWarehouse[k] = v;
    }
    return {
      id: p.id,
      sku: p.sku,
      barcode: p.barcode ?? '',
      name: p.name,
      uom: p.uom,
      iqdPrice: p.iqdPrice,
      usdPrice: p.usdPrice,
      iqdCost: p.costCurrencyCode === 'IQD' ? p.averageUnitCost : 0,
      usdCost: p.costCurrencyCode === 'USD' ? p.averageUnitCost : 0,
      costCurrencyCode: p.costCurrencyCode,
      reorderLevel: p.reorderLevel,
      totalStock: p.totalStock,
      rowVersion: p.rowVersion ?? '',
      stockByWarehouse,
      stockVersionsByWarehouse: p.warehouseStockVersions,
    };
  });

  const customers: Customer[] = custDtos.map((c) => ({
    id: c.id,
    name: c.name,
    city: c.city,
    iqdBal: c.balanceIqd,
    iqdLimit: c.iqdCreditLimit,
    usdBal: c.balanceUsd,
    usdLimit: c.usdCreditLimit,
    statementCurr: 'IQD',
    statementRows: [],
  }));
  const custNameById = new Map(customers.map((c) => [c.id, c.name]));

  const suppliers: Supplier[] = supDtos.map((s) => ({
    id: s.id,
    name: s.name,
    contact: s.contact,
    iqdPayable: s.balanceIqd,
    usdPayable: s.balanceUsd,
  }));
  const supNameById = new Map(suppliers.map((s) => [s.id, s.name]));

  const salesInvoices: SalesInvoiceRecord[] = saleDtos.map((s) => ({
    id: s.id,
    customerId: s.customerId,
    customerName: custNameById.get(s.customerId) ?? 'عميل',
    warehouseId: s.warehouseId,
    warehouseName: whNameById.get(s.warehouseId) ?? 'مخزن',
    packSummary: s.invoiceNumber,
    currency: s.currencyCode,
    total: s.totalAmount,
    paid: s.paidAmount,
    remaining: s.remainingAmount,
    overrideApproved: s.creditOverrideApproved,
    returned: s.isReturned,
    lines: [],
  }));

  const purchases: PurchaseInvoiceRecord[] = purDtos.map((p) => ({
    id: p.id,
    invoiceNumber: p.invoiceNumber,
    supplierId: p.supplierId,
    supplierName: supNameById.get(p.supplierId) ?? 'مورد',
    warehouseId: p.warehouseId,
    warehouseName: whNameById.get(p.warehouseId) ?? 'مخزن',
    currency: p.currencyCode,
    total: p.totalAmount,
    paid: p.paidAmount,
    remaining: p.remainingAmount,
    itemCount: p.itemCount ?? 1,
    status: mapPurchaseStatus(p.status),
    lines: p.lines ?? [],
  }));

  const ledgerEntries: LedgerEntry[] = saleDtos.map((s) => {
    const custName = custNameById.get(s.customerId) ?? 'عميل';
    const paidPct = s.totalAmount > 0 ? Math.round((s.paidAmount / s.totalAmount) * 100) : 100;
    const isRisk = s.creditOverrideApproved || s.remainingAmount > 0;
    const tags: Array<'iqd' | 'usd' | 'risk'> = [s.currencyCode === 'USD' ? 'usd' : 'iqd'];
    if (isRisk) tags.push('risk');
    return {
      id: s.invoiceNumber,
      partyName: custName,
      partyMeta: `${whNameById.get(s.warehouseId) ?? 'مخزن'} · ${new Date(s.createdAtUtc).toLocaleDateString('ar-IQ')}`,
      initials: custName.slice(0, 2),
      currency: s.currencyCode,
      total: s.totalAmount,
      paidPercent: paidPct,
      remaining: s.remainingAmount,
      statusLabel: s.isReturned
        ? 'مرتجع بيع'
        : s.creditOverrideApproved
          ? 'تجاوز سقف (معتمد)'
          : s.remainingAmount === 0
            ? 'مدفوعة بالكامل'
            : 'آجل',
      statusTone: s.isReturned ? 'warn' : s.creditOverrideApproved ? 'danger' : s.remainingAmount === 0 ? 'ok' : 'warn',
      tags,
      overrideApproved: s.creditOverrideApproved,
    };
  });

  return {
    user,
    warehouses,
    products,
    customers,
    suppliers,
    salesInvoices,
    salesPagination: {
      page: salePaged.page,
      pageSize: salePaged.pageSize,
      totalCount: salePaged.totalCount,
      totalPages: salePaged.totalPages,
    },
    purchases,
    purchasesPagination: {
      page: purPaged.page,
      pageSize: purPaged.pageSize,
      totalCount: purPaged.totalCount,
      totalPages: purPaged.totalPages,
    },
    ledgerEntries,
    dashboard,
    reports,
  };
}

export async function fetchCustomerStatement(
  customerId: string,
  currency: Currency,
): Promise<{ currentBalance: number; rows: StatementRow[] }> {
  const dto = await apiClient.request<{
    currentBalance: number;
    lines: Array<{
      createdAtUtc: string;
      referenceNumber: string;
      description: string;
      debit: number;
      credit: number;
      runningBalance: number;
    }>;
  }>(`/customers/${customerId}/statement?currency=${currency}`);

  return {
    currentBalance: dto.currentBalance,
    rows: dto.lines.map((l) => ({
      date: new Date(l.createdAtUtc).toLocaleDateString('ar-IQ'),
      description: `${l.description} (${l.referenceNumber})`,
      debit: l.debit,
      credit: l.credit,
      balance: l.runningBalance,
    })),
  };
}

export async function fetchSalesInvoicePrint(invoiceId: string): Promise<{
  id: string;
  invoiceNumber: string;
  customerName: string;
  warehouseName: string;
  currencyCode: Currency;
  totalAmount: number;
  paidAmount: number;
  remainingAmount: number;
  lines: Array<{
    productId: string;
    productName: string;
    quantity: number;
    unitPrice: number;
    lineTotal: number;
  }>;
}> {
  return apiClient.request(`/sales-invoices/${invoiceId}/print`);
}

export async function apiCreateSale(params: {
  customerId: string;
  warehouseId: string;
  currencyCode: Currency;
  paidAmount: number;
  creditOverrideRequested: boolean;
  invoiceExchangeRate: number;
  idempotencyKey: string;
  lines: Array<{ productId: string; quantity: number }>;
}) {
  return apiClient.request<{ id: string; invoiceNumber: string; creditOverrideApproved: boolean }>('/sales-invoices', {
    method: 'POST',
    idempotencyKey: params.idempotencyKey,
    body: {
      customerId: params.customerId,
      warehouseId: params.warehouseId,
      currencyCode: params.currencyCode,
      paidAmount: params.paidAmount,
      creditOverrideRequested: params.creditOverrideRequested,
      invoiceExchangeRate: params.invoiceExchangeRate,
      lines: params.lines,
    },
  });
}

export async function apiReturnSale(invoiceId: string, idempotencyKey: string) {
  return apiClient.request(`/sales-invoices/${invoiceId}/return`, {
    method: 'POST',
    idempotencyKey,
  });
}

export async function apiCreatePurchase(params: {
  supplierId: string;
  warehouseId: string;
  currencyCode: Currency;
  invoiceExchangeRate: number;
  paidAmount: number;
  idempotencyKey: string;
  lines: Array<{ productId: string; quantity: number; unitCost: number }>;
}) {
  return apiClient.request<{ id: string; invoiceNumber: string; itemCount: number }>('/purchase-invoices', {
    method: 'POST',
    idempotencyKey: params.idempotencyKey,
    body: {
      supplierId: params.supplierId,
      warehouseId: params.warehouseId,
      currencyCode: params.currencyCode,
      invoiceExchangeRate: params.invoiceExchangeRate,
      paidAmount: params.paidAmount,
      lines: params.lines,
    },
  });
}

export async function apiPurchaseAction(
  purchaseId: string,
  action: 'void' | 'credit_note',
  idempotencyKey: string,
  confirmedCreditNoteAmount?: number,
  returnedLines: Array<{ productId: string; returnedQuantity: number }> = [],
) {
  const path = action === 'void' ? `/purchase-invoices/${purchaseId}/void` : `/purchase-invoices/${purchaseId}/return`;
  return apiClient.request(path, {
    method: 'POST',
    idempotencyKey,
    body: action === 'credit_note' ? { confirmedCreditNoteAmount, returnedLines } : undefined,
  });
}

export async function apiCreateCustomer(
  params: { name: string; city: string; iqdCreditLimit: number; usdCreditLimit: number },
  idempotencyKey: string,
) {
  return apiClient.request<BackendCustomerDto>('/customers', {
    method: 'POST',
    body: params,
    idempotencyKey,
  });
}

export async function apiUpdateCustomer(
  customerId: string,
  params: {
    name: string;
    city: string;
    iqdCreditLimit: number;
    usdCreditLimit: number;
  },
) {
  return apiClient.request<BackendCustomerDto>(`/customers/${customerId}`, {
    method: 'PUT',
    body: params,
  });
}

export async function apiArchiveCustomer(customerId: string) {
  return apiClient.request<void>(`/customers/${customerId}`, {
    method: 'DELETE',
  });
}

export async function apiRecordReceipt(params: {
  customerId: string;
  currencyCode: Currency;
  amount: number;
  idempotencyKey: string;
  referenceNumber?: string;
  description?: string;
}) {
  return apiClient.request<{ ledgerEntryId: string; amount: number; runningBalance: number }>(
    `/customers/${params.customerId}/receipts`,
    {
      method: 'POST',
      idempotencyKey: params.idempotencyKey,
      body: {
        currencyCode: params.currencyCode,
        amount: params.amount,
        referenceNumber: params.referenceNumber,
        description: params.description,
      },
    },
  );
}

export async function apiCreateSupplier(params: { name: string; contact: string }, idempotencyKey: string) {
  return apiClient.request<BackendSupplierDto>('/suppliers', {
    method: 'POST',
    body: params,
    idempotencyKey,
  });
}

export async function apiUpdateSupplier(supplierId: string, params: { name: string; contact: string }) {
  return apiClient.request<BackendSupplierDto>(`/suppliers/${supplierId}`, {
    method: 'PUT',
    body: params,
  });
}

export async function apiArchiveSupplier(supplierId: string) {
  return apiClient.request<void>(`/suppliers/${supplierId}`, {
    method: 'DELETE',
  });
}

export async function apiRecordSupplierPayment(params: {
  supplierId: string;
  currencyCode: Currency;
  amount: number;
  idempotencyKey: string;
}) {
  return apiClient.request<{ ledgerEntryId: string }>(`/suppliers/${params.supplierId}/payments`, {
    method: 'POST',
    idempotencyKey: params.idempotencyKey,
    body: {
      currencyCode: params.currencyCode,
      amount: params.amount,
    },
  });
}

export async function apiCreateProduct(params: {
  sku: string;
  barcode: string;
  name: string;
  uom: string;
  iqdPrice: number;
  usdPrice: number;
}, idempotencyKey: string) {
  return apiClient.request('/products', {
    method: 'POST',
    idempotencyKey,
    body: {
      sku: params.sku,
      barcode: params.barcode || null,
      name: params.name,
      uom: params.uom,
      iqdPrice: params.iqdPrice,
      usdPrice: params.usdPrice,
      reorderLevel: 10,
      costCurrencyCode: 'IQD',
    },
  });
}

export async function apiUpdateProduct(
  productId: string,
  params: {
    sku: string;
    barcode: string;
    name: string;
    uom: string;
    iqdPrice: number;
    usdPrice: number;
    reorderLevel: number;
    rowVersion: string;
  },
) {
  return apiClient.request<BackendProductDto>(`/products/${productId}`, {
    method: 'PUT',
    body: {
      sku: params.sku,
      barcode: params.barcode || null,
      name: params.name,
      uom: params.uom,
      iqdPrice: params.iqdPrice,
      usdPrice: params.usdPrice,
      reorderLevel: params.reorderLevel,
      rowVersion: params.rowVersion,
    },
  });
}

export async function apiArchiveProduct(productId: string) {
  return apiClient.request<void>(`/products/${productId}`, {
    method: 'DELETE',
  });
}

export async function apiCreateWarehouse(params: { name: string; location: string }) {
  return apiClient.request<BackendWarehouseDto>('/warehouses', {
    method: 'POST',
    body: params,
  });
}

export async function apiArchiveWarehouse(warehouseId: string) {
  return apiClient.request<void>(`/warehouses/${warehouseId}`, {
    method: 'DELETE',
  });
}

export async function apiAdjustStock(params: {
  productId: string;
  warehouseId: string;
  adjustmentType: 'AdjustmentIn' | 'AdjustmentOut';
  quantity: number;
  reasonCode: string;
  notes: string;
  idempotencyKey: string;
}) {
  return apiClient.request('/inventory/adjustments', {
    method: 'POST',
    idempotencyKey: params.idempotencyKey,
    body: {
      productId: params.productId,
      warehouseId: params.warehouseId,
      adjustmentType: params.adjustmentType,
      quantity: params.quantity,
      reasonCode: params.reasonCode,
      notes: params.notes,
    },
  });
}

export async function apiTransferStock(params: {
  productId: string;
  fromWarehouseId: string;
  toWarehouseId: string;
  quantity: number;
  idempotencyKey: string;
}) {
  return apiClient.request('/inventory/transfers', {
    method: 'POST',
    idempotencyKey: params.idempotencyKey,
    body: {
      productId: params.productId,
      fromWarehouseId: params.fromWarehouseId,
      toWarehouseId: params.toWarehouseId,
      quantity: params.quantity,
    },
  });
}

export function apiSubmitStocktake(params: {
  warehouseId: string;
  items: Array<{ productId: string; countedQuantity: number; bookRowVersion: string }>;
}) {
  return apiClient.request<BackendStocktakeSessionDto>('/inventory/stocktakes', {
    method: 'POST',
    body: {
      warehouseId: params.warehouseId,
      items: params.items,
    },
  });
}

export function apiApproveStocktake(sessionId: string, idempotencyKey: string) {
  return apiClient.request<BackendStocktakeSessionDto>(`/inventory/stocktakes/${sessionId}/approve`, {
    method: 'POST',
    idempotencyKey,
  });
}


export interface PublicDemoRequestPayload {
  fullName: string;
  companyName: string;
  city: string;
  phone: string;
  warehouseCount: number;
  notes?: string;
  website?: string;
}

export interface PublicDemoRequestResult {
  accepted: boolean;
  requestId?: string;
  deliveredViaWebhook: boolean;
  message: string;
}

export async function apiSubmitDemoRequest(
  payload: PublicDemoRequestPayload,
): Promise<PublicDemoRequestResult> {
  const response = await fetch('/api/v1/public/demo-requests', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(payload),
  });
  const text = await response.text();
  let parsed: Record<string, unknown> = {};
  if (text) {
    try {
      parsed = JSON.parse(text) as Record<string, unknown>;
    } catch {
      parsed = {};
    }
  }
  if (!response.ok) {
    const errors = parsed.errors as Record<string, string[]> | undefined;
    const firstErr = errors ? Object.values(errors).flat()[0] : undefined;
    const detail =
      firstErr ??
      (typeof parsed.detail === 'string' ? parsed.detail : undefined) ??
      (typeof parsed.title === 'string' ? parsed.title : undefined) ??
      'تعذر إرسال طلب العرض التجريبي حالياً.';
    throw new Error(detail);
  }
  return {
    accepted: Boolean(parsed.accepted),
    requestId: typeof parsed.requestId === 'string' ? parsed.requestId : undefined,
    deliveredViaWebhook: Boolean(parsed.deliveredViaWebhook),
    message:
      typeof parsed.message === 'string'
        ? parsed.message
        : 'تم استلام طلب العرض التجريبي بنجاح.',
  };
}
