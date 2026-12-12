// Sample data for UI checks. Nothing here talks to a server.
const wh = [{ id: 'w1', name: 'المخزن الرئيسي' }, { id: 'w2', name: 'مخزن الكرادة' }, { id: 'w3', name: 'مخزن جميلة' }];
const prods = [['زيت طعام 1.5 لتر', 168, 44, 25000], ['رز بسمتي 10 كغم', 320, 120, 32000], ['سكر أبيض 25 كغم', 95, 40, 41000], ['شاي سيلاني 400 غم', 210, 64, 9000], ['معجون طماطة 800 غم', 14, 6, 3500], ['طحين صفر 50 كغم', 76, 22, 38000]]
  .map(([name, a, b, price], i) => ({ id: `p${i}`, sku: `TC-10${i}`, barcode: `62810000${i}`, name, uom: 'كرتون', iqdPrice: price, usdPrice: Math.round(price / 1450), reorderLevel: 30, costCurrencyCode: 'IQD', averageUnitCost: Math.round(price * 0.82), totalStock: a + b, warehouseStock: { w1: a, w2: b, w3: 0 }, warehouseStockVersions: { w1: 'v', w2: 'v', w3: 'v' }, rowVersion: 'r' }));
const custs = [['أسواق المنصور', 'بغداد', 4250000, 0], ['مركز الرافدين', 'البصرة', 2900000, 1200], ['تجارة دجلة', 'الموصل', 1550000, 350], ['أسواق الزوراء', 'أربيل', 820000, 0], ['مخازن الفرات', 'النجف', 0, 2400]]
  .map(([name, city, iqd, usd], i) => ({ id: `c${i}`, name, city, iqdCreditLimit: 9000000, usdCreditLimit: 5000, balanceIqd: iqd, balanceUsd: usd, isActive: true }));
const sups = [{ id: 's1', name: 'شركة النخيل للتجهيز', contact: '07700000000', balanceIqd: 6400000, balanceUsd: 3100, isActive: true }];
const days = [3.2, 4.1, 2.8, 5.6, 4.9, 6.8, 7.4].map((m, i) => ({ date: `2026-12-0${i + 1}`, totalIqd: m * 1e6, totalUsd: m * 420 }));
const sales = [0, 1, 2, 3, 4, 5].map((i) => ({ id: `i${i}`, invoiceNumber: `INV-2026-0${148 - i}`, customerId: `c${i % 5}`, warehouseId: `w${1 + (i % 2)}`, currencyCode: i === 2 ? 'USD' : 'IQD', totalAmount: [500000, 1180000, 1250, 760000, 2050000, 410000][i], paidAmount: [200000, 1180000, 900, 0, 1000000, 410000][i], remainingAmount: [300000, 0, 350, 760000, 1050000, 0][i], isReturned: false, creditOverrideApproved: false, createdAtUtc: `2026-12-0${7 - i}T09:30:00Z` }));
const purchases = [{ id: 'b1', invoiceNumber: 'PUR-2026-0031', supplierId: 's1', warehouseId: 'w1', currencyCode: 'IQD', totalAmount: 4200000, paidAmount: 1000000, remainingAmount: 3200000, status: 'Unallocated', createdAtUtc: '2026-12-05T08:00:00Z', itemCount: 3 }];
const profit = (currencyCode, net, g) => ({ currencyCode, invoiceCount: 148, grossSales: net, returnsTotal: 0, netSales: net, estimatedCogs: net - g, estimatedGrossProfit: g });
const aging = (cur, key) => custs.filter((c) => c[key]).map((c) => ({ customerId: c.id, customerName: c.name, currencyCode: cur, current0To30: Math.round(c[key] * 0.6), days31To60: Math.round(c[key] * 0.3), days60Plus: Math.round(c[key] * 0.1), totalDebt: c[key] }));
const paged = (items) => ({ items, page: 1, pageSize: 50, totalCount: items.length, totalPages: 1 });

export const sampleBody = (path) => {
  if (path === '/auth/me') return { userId: 'u', tenantId: 't', email: 'owner@example.com', fullName: 'صاحب المحل', role: 'Owner' };
  if (path === '/auth/csrf') return { csrfToken: 'x' };
  if (path === '/warehouses') return wh;
  if (path === '/products') return prods;
  if (path === '/customers') return custs;
  if (path === '/suppliers') return sups;
  if (path === '/sales-invoices') return paged(sales);
  if (path === '/purchase-invoices') return paged(purchases);
  if (path === '/dashboard') return { totalSalesIqd: 34800000, totalSalesUsd: 14600, totalReceivablesIqd: 9520000, totalReceivablesUsd: 3950, totalPayablesIqd: 6400000, totalPayablesUsd: 3100, lowStockCount: 1, productCount: 6, warehouseCount: 3, weeklySales: days };
  if (path === '/reports/operational') return { warehouseValuations: wh.map((w, i) => ({ warehouseId: w.id, warehouseName: w.name, totalQuantity: [883, 296, 0][i], valuationIqd: [24300000, 8100000, 0][i], valuationUsd: 0 })), customerAgingIqd: aging('IQD', 'balanceIqd'), customerAgingUsd: aging('USD', 'balanceUsd'), supplierPayables: [{ supplierId: 's1', supplierName: sups[0].name, payableIqd: 6400000, payableUsd: 3100 }], salesProfitIqd: profit('IQD', 34800000, 6100000), salesProfitUsd: profit('USD', 14600, 2480), generatedAtUtc: '2026-12-07T10:00:00Z', salesProfitPeriod: 'all' };
  if (path.endsWith('/statement')) return { currentBalance: 4250000, lines: [{ createdAtUtc: '2026-12-02T09:00:00Z', referenceNumber: 'INV-2026-0143', description: 'فاتورة بيع', debit: 4750000, credit: 0, runningBalance: 4750000 }, { createdAtUtc: '2026-12-05T11:00:00Z', referenceNumber: 'RCPT-2026-0021', description: 'سند قبض', debit: 0, credit: 500000, runningBalance: 4250000 }] };
  if (path.endsWith('/print')) return { id: 'i0', invoiceNumber: 'INV-2026-0148', customerName: custs[0].name, warehouseName: wh[0].name, currencyCode: 'IQD', totalAmount: 500000, paidAmount: 200000, remainingAmount: 300000, lines: [{ productId: 'p0', productName: prods[0].name, quantity: 20, unitPrice: 25000, lineTotal: 500000 }] };
  return [];
};
