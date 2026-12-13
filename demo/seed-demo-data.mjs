// TradeCore interview demo: adds realistic Iraqi sample activity to a FRESH demo database.
//
// Every record goes through the real public API (the same handlers the UI uses), so stock,
// moving-average cost and customer/supplier balances stay consistent. Nothing writes SQL.
//
// Usage (backend must already be running on the demo DB, see start-backend.ps1):
//   node demo/seed-demo-data.mjs
// Optional env: TRADECORE_API_URL (default http://localhost:5080)
//
// Credentials are the TEST-ONLY defaults from DevDataSeeder (env overrides supported).

import { randomUUID } from 'node:crypto';

const API = (process.env.TRADECORE_API_URL ?? 'http://localhost:5080').replace(/\/$/, '') + '/api/v1';
const OWNER_EMAIL = process.env.TRADECORE_SEED_OWNER_EMAIL ?? 'owner@tradecore.local';
const OWNER_PASSWORD = process.env.TRADECORE_SEED_OWNER_PASSWORD ?? 'TradeCore!Test123';

// Fixed ids created by DevDataSeeder.
const WH = {
  jamila: '22222222-2222-2222-2222-222222222221',
  shorja: '22222222-2222-2222-2222-222222222222',
  karrada: '22222222-2222-2222-2222-222222222223',
};
const SEEDED_CUSTOMERS = {
  mansour: '44444444-4444-4444-4444-444444444441',
  noor: '44444444-4444-4444-4444-444444444442',
};
const SEEDED_SUPPLIERS = {
  rafidain: '55555555-5555-5555-5555-555555555551',
  dijla: '55555555-5555-5555-5555-555555555552',
};
const USD_RATE = 1480; // IQD per USD, used on USD invoices

// ---- tiny HTTP client with a cookie jar ---------------------------------------------------
const jar = new Map();
let csrfToken = '';

async function call(method, path, body) {
  const headers = { Accept: 'application/json' };
  if (jar.size) headers.Cookie = [...jar].map(([k, v]) => `${k}=${v}`).join('; ');
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (method !== 'GET') {
    if (csrfToken) headers['X-CSRF-TOKEN'] = csrfToken;
    headers['Idempotency-Key'] = randomUUID();
  }
  const res = await fetch(API + path, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
  for (const c of res.headers.getSetCookie()) {
    const [pair] = c.split(';');
    const i = pair.indexOf('=');
    jar.set(pair.slice(0, i).trim(), pair.slice(i + 1).trim());
  }
  const text = await res.text();
  const data = text ? JSON.parse(text) : null;
  if (!res.ok) {
    throw new Error(`${method} ${path} -> ${res.status}\n${JSON.stringify(data, null, 2)}`);
  }
  return data;
}

const fmt = (n) => Number(n).toLocaleString('en-US');

// ---- main ---------------------------------------------------------------------------------
console.log(`Seeding demo activity via ${API}`);

const login = await call('POST', '/auth/login', { email: OWNER_EMAIL, password: OWNER_PASSWORD });
csrfToken = login.csrfToken;
console.log(`Logged in as ${login.user.fullName} (${login.user.role})`);

// Guard: only ever run on a fresh demo DB (base seed only, no transactions yet).
const existingSales = await call('GET', '/sales-invoices?page=1&pageSize=1');
const existingPurchases = await call('GET', '/purchase-invoices?page=1&pageSize=1');
const existingProducts = await call('GET', '/products');
if (existingSales.totalCount > 0 || existingPurchases.totalCount > 0 || existingProducts.length > 3) {
  console.error('ABORT: this database already has activity. Run demo/reset-demo-db.ps1 first, then restart the backend.');
  process.exit(2);
}

const productId = Object.fromEntries(existingProducts.map((p) => [p.sku, p.id]));

// 1. Products (stock arrives later via purchase invoices)
const newProducts = [
  ['RICE-BAS', '6281004000104', 'رز بسمتي هندي 10 كغم', 'كيس (10 كغم)', 28000, 19, 23500, 30],
  ['FLR-50K', '6281004000105', 'طحين صفر 50 كغم', 'كيس (50 كغم)', 38000, 26, 32000, 25],
  ['TOM-800', '6281004000106', 'معجون طماطة 800 غم', 'كرتون (12 علبة)', 21000, 14, 17000, 20],
  ['LEN-RED', '6281004000107', 'عدس أحمر 25 كغم', 'كيس (25 كغم)', 45000, 30, 38000, 10],
  ['GHE-2K', '6281004000108', 'دهن حر 2 كغم', 'كرتون (6 علب)', 87000, 59, 74000, 8],
  ['DET-3K', '6281004000109', 'مسحوق غسيل 3 كغم', 'كرتون (6 أكياس)', 54000, 36, 45000, 12],
  ['CHK-FRZ', '6281004000110', 'دجاج مجمد 900 غم', 'كرتون (10 قطع)', 36000, 24, 30500, 15],
  ['WTR-500', '6281004000111', 'ماء شرب 500 مل', 'كرتون (24 قنينة)', 3500, 2.5, 2600, 100],
  ['DAT-ZAH', '6281004000112', 'تمر زهدي عراقي 5 كغم', 'كرتون (5 كغم)', 15000, 10, 11000, 20],
];
for (const [sku, barcode, name, uom, iqdPrice, usdPrice, initialUnitCost, reorderLevel] of newProducts) {
  const p = await call('POST', '/products', {
    sku, barcode, name, uom, iqdPrice, usdPrice, initialUnitCost, costCurrencyCode: 'IQD', reorderLevel,
  });
  productId[sku] = p.id;
}
console.log(`Products: +${newProducts.length}`);

// 2. Customers and suppliers
const customerId = { ...SEEDED_CUSTOMERS };
for (const [key, name, city, iqdCreditLimit, usdCreditLimit] of [
  ['kafeel', 'أسواق الكفيل للجملة', 'كربلاء', 8000000, 5000],
  ['furat', 'مخازن الفرات الأوسط', 'النجف', 6000000, 4000],
  ['hadba', 'شركة الحدباء التجارية', 'الموصل', 5000000, 3000],
  ['zain', 'أسواق زين أربيل', 'أربيل', 7000000, 6000],
]) {
  customerId[key] = (await call('POST', '/customers', { name, city, iqdCreditLimit, usdCreditLimit })).id;
}
const supplierId = { ...SEEDED_SUPPLIERS };
for (const [key, name, contact] of [
  ['baghdadFood', 'شركة بغداد لتجارة المواد الغذائية', '0771-234-5678'],
  ['mosulDet', 'مصنع نينوى للمنظفات', '0750-987-6543'],
]) {
  supplierId[key] = (await call('POST', '/suppliers', { name, contact })).id;
}
console.log('Customers: +4, Suppliers: +2');

// 3. Purchase invoices (stock in + MWAC cost)
const purchases = [
  [supplierId.rafidain, WH.jamila, 'IQD', 1, 4000000, [['RICE-BAS', 120, 23500], ['FLR-50K', 60, 32000], ['LEN-RED', 40, 38000]]],
  [supplierId.dijla, WH.shorja, 'IQD', 1, 2910000, [['TOM-800', 80, 17000], ['DAT-ZAH', 70, 11000], ['WTR-500', 300, 2600]]],
  [supplierId.baghdadFood, WH.karrada, 'IQD', 1, 1500000, [['GHE-2K', 30, 74000], ['CHK-FRZ', 50, 30500]]],
  [supplierId.mosulDet, WH.jamila, 'USD', USD_RATE, 500, [['DET-3K', 40, 30]]],
];
for (const [sup, wh, currencyCode, invoiceExchangeRate, paidAmount, lines] of purchases) {
  const inv = await call('POST', '/purchase-invoices', {
    supplierId: sup, warehouseId: wh, currencyCode, invoiceExchangeRate, paidAmount,
    lines: lines.map(([sku, quantity, unitCost]) => ({ productId: productId[sku], quantity, unitCost })),
  });
  console.log(`  Purchase ${inv.invoiceNumber}: ${fmt(inv.totalAmount)} ${currencyCode}, paid ${fmt(inv.paidAmount)}`);
}

// 4. Sales invoices (stock out, receivables, credit-limit checks)
const sales = [
  [customerId.mansour, WH.jamila, 'IQD', 1, 2450000, [['OIL-5L', 10], ['RICE-BAS', 25], ['SUG-50K', 15]]],
  [customerId.kafeel, WH.jamila, 'IQD', 1, 1000000, [['FLR-50K', 20], ['LEN-RED', 10], ['TEA-CEY', 8]]],
  [customerId.furat, WH.shorja, 'IQD', 1, 0, [['TOM-800', 30], ['DAT-ZAH', 25], ['WTR-500', 100]]],
  [customerId.zain, WH.karrada, 'USD', USD_RATE, 400, [['GHE-2K', 10], ['CHK-FRZ', 15]]],
  [customerId.hadba, WH.jamila, 'IQD', 1, 500000, [['DET-3K', 12], ['RICE-BAS', 30]]],
  [customerId.noor, WH.shorja, 'IQD', 1, 328000, [['OIL-5L', 4]]],
  [customerId.mansour, WH.karrada, 'IQD', 1, 0, [['TEA-CEY', 6], ['GHE-2K', 5]]],
  [customerId.mansour, WH.jamila, 'USD', USD_RATE, 840, [['SUG-50K', 20]]],
];
for (const [cust, wh, currencyCode, invoiceExchangeRate, paidAmount, lines] of sales) {
  const inv = await call('POST', '/sales-invoices', {
    customerId: cust, warehouseId: wh, currencyCode, invoiceExchangeRate, paidAmount, creditOverrideRequested: false,
    lines: lines.map(([sku, quantity]) => ({ productId: productId[sku], quantity })),
  });
  console.log(`  Sale ${inv.invoiceNumber}: ${inv.customerName} ${fmt(inv.totalAmount)} ${currencyCode}, remaining ${fmt(inv.remainingAmount)}`);
}

// 5. Receipts, supplier payment, transfer, damage write-off (drops red lentils under reorder level)
await call('POST', `/customers/${customerId.kafeel}/receipts`, { currencyCode: 'IQD', amount: 500000, referenceNumber: null, description: 'دفعة نقدية - مندوب كربلاء' });
await call('POST', `/customers/${customerId.furat}/receipts`, { currencyCode: 'IQD', amount: 400000, referenceNumber: null, description: 'حوالة مصرفية' });
await call('POST', `/suppliers/${supplierId.rafidain}/payments`, { currencyCode: 'IQD', amount: 1000000, referenceNumber: null, description: 'دفعة جزئية عن فاتورة الشراء' });
await call('POST', '/inventory/transfers', { productId: productId['OIL-5L'], fromWarehouseId: WH.jamila, toWarehouseId: WH.karrada, quantity: 15 });
await call('POST', '/inventory/adjustments', {
  productId: productId['LEN-RED'], warehouseId: WH.jamila, adjustmentType: 'AdjustmentOut', quantity: 22,
  reasonCode: 'DAMAGED', notes: 'أكياس تالفة بسبب الرطوبة في المخزن',
});
console.log('Receipts: 2, Supplier payments: 1, Transfers: 1, Adjustments: 1');

// 6. Summary from the live dashboard
const d = await call('GET', '/dashboard');
console.log('\nDashboard after seeding:');
console.log(`  Sales      IQD ${fmt(d.totalSalesIqd)} | USD ${fmt(d.totalSalesUsd)}`);
console.log(`  Receivable IQD ${fmt(d.totalReceivablesIqd)} | USD ${fmt(d.totalReceivablesUsd)}`);
console.log(`  Payable    IQD ${fmt(d.totalPayablesIqd)} | USD ${fmt(d.totalPayablesUsd)}`);
console.log(`  Products ${d.productCount}, Warehouses ${d.warehouseCount}, Low stock ${d.lowStockCount}`);
console.log('\nDone.');
