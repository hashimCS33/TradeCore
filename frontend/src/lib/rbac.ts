import type { AuthUserDto } from '@/lib/apiClient';

export type TradeRole = AuthUserDto['role'];

export function getArabicRoleLabel(role?: string | null): string {
  switch (role) {
    case 'Owner':
      return 'المالك';
    case 'WarehouseManager':
      return 'مدير المخزن';
    case 'SalesClerk':
      return 'موظف المبيعات';
    case 'PlatformAdmin':
      return 'مدير المنصة';
    default:
      return role ?? '';
  }
}

export function canManageCatalog(role?: string | null): boolean {
  return role === 'Owner' || role === 'WarehouseManager';
}

export function canManagePurchases(role?: string | null): boolean {
  return role === 'Owner' || role === 'WarehouseManager';
}

export function canVoidOrReturnPurchase(role?: string | null): boolean {
  return role === 'Owner';
}

export function canRecordSupplierPayment(role?: string | null): boolean {
  return role === 'Owner';
}

export function canApproveCreditOverride(role?: string | null): boolean {
  return role === 'Owner';
}

export function canArchiveParty(role?: string | null): boolean {
  return role === 'Owner';
}

export function canCreateSalesOrReceipts(role?: string | null): boolean {
  return role === 'Owner' || role === 'SalesClerk';
}

export function canReturnSales(role?: string | null): boolean {
  return role === 'Owner' || role === 'WarehouseManager';
}

export function canViewSalesHub(role?: string | null): boolean {
  return canCreateSalesOrReceipts(role) || canReturnSales(role) || role === 'PlatformAdmin';
}

export function canViewPurchasesHub(role?: string | null): boolean {
  return role === 'Owner' || role === 'WarehouseManager' || role === 'PlatformAdmin';
}

export function getVisibleHubs(role?: string | null): ReadonlyArray<
  'dashboard' | 'sales' | 'purchases' | 'inventory' | 'reports'
> {
  const hubs: Array<'dashboard' | 'sales' | 'purchases' | 'inventory' | 'reports'> = ['dashboard'];
  if (canViewSalesHub(role)) hubs.push('sales');
  if (canViewPurchasesHub(role)) hubs.push('purchases');
  hubs.push('inventory', 'reports');
  return hubs;
}

export type SalesTabId = 'new-sale' | 'invoices' | 'customers';

export function getSalesTabIds(role?: string | null): ReadonlyArray<SalesTabId> {
  const tabs: SalesTabId[] = [];
  if (canCreateSalesOrReceipts(role)) tabs.push('new-sale');
  tabs.push('invoices');
  if (role !== 'WarehouseManager') tabs.push('customers');
  return tabs;
}
